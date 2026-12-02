using System.Net;
using System.Net.Mail;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Komunidad.Application.Audit;
using Komunidad.Api;
using Komunidad.Api.Endpoints;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Komunidad.IntegrationTests;

[Collection("PostgreSQL")]
public sealed class MembershipAdministrationTests(PostgresFixture database) : IAsyncLifetime
{
    private const string Password = "Synthetic-Password-29!";
    private readonly AuthApplication app = new(database) { MailTransport = new CaptureMail() };

    private sealed class CaptureMail : IInvitationMailTransport
    {
        public bool Fail { get; set; }
        public string? Address { get; private set; }
        public string? Body { get; private set; }
        public string? Subject { get; private set; }
        public int SentCount { get; private set; }

        public Task SendAsync(MailMessage message, CancellationToken cancellationToken)
        {
            Address = message.To.Single().Address;
            Body = message.Body;
            Subject = message.Subject;
            SentCount++;
            return Fail ? Task.FromException(new SmtpException("Synthetic delivery failure")) : Task.CompletedTask;
        }
    }
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await app.DisposeAsync();

    private async Task<ApplicationUser> CreateUserAsync(string? username = null)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = username ?? "synthetic-" + Guid.NewGuid().ToString("N") };
        Assert.True((await manager.CreateAsync(user, Password)).Succeeded);
        return user;
    }

    private async Task<Guid> GrantAsync(ApplicationUser user, AssociationRole role, Guid? tenantId = null, DateTimeOffset? endsAt = null)
    {
        var tenant = tenantId ?? Guid.NewGuid();
        await using var context = database.CreateContext(tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        if (tenantId is null) { context.Associations.Add(new Association(tenant, "Synthetic association", AssociationType.Hoa)); }
        context.Memberships.Add(new Membership(tenant, user.Id, role, app.Clock.Now.AddDays(-1), endsAt ?? app.Clock.Now.AddDays(30)));
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return tenant;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, HttpMethod? method = null)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf");
        csrf.EnsureSuccessStatusCode();
        var token = (await csrf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task BoardResolutionIsSavedWithTheApprovalAndRestrictedToTheAssociation()
    {
        var admin = await AdministratorAsync();
        using var proposer = admin.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        var otherAdmin = await AdministratorAsync();
        using var outsider = otherAdmin.Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, owner);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var settings = $"/api/v1/associations/{admin.Tenant}/settings";
        using var proposalResponse = await PostAsync(proposer, settings + "/payments.convenience_fee_enabled",
            new { value = true, reason = "board_decision" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposalResponse.StatusCode);
        var proposal = (await proposalResponse.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        var path = settings + $"/versions/{proposal.Id}";
        var pdf = "%PDF-1.4\n% synthetic board resolution\n%%EOF\n"u8.ToArray();
        var digest = Convert.ToHexStringLower(SHA256.HashData(pdf));

        await AssertUploadStatusAsync(proposer, pdf, HttpStatusCode.Forbidden);
        await AssertUploadStatusAsync(board, "wrong file"u8.ToArray(), HttpStatusCode.BadRequest);
        await AssertUploadStatusAsync(board, new byte[SettingResolution.MaxBytes + 1], HttpStatusCode.BadRequest);
        using (var missing = await board.GetAsync(path + "/resolution"))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        var pending = (await board.GetFromJsonAsync<AdministrationPage<SettingHistoryItem>>(settings + "/history?pendingOnly=true"))!;
        Assert.Null(Assert.Single(pending.Items).ResolutionSha256);

        using var approval = await UploadAsync(board, pdf);
        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);
        Assert.Equal(digest, (await approval.Content.ReadFromJsonAsync<SettingHistoryItem>())!.ResolutionSha256);
        await AssertUploadStatusAsync(board, pdf, HttpStatusCode.Conflict);

        var history = (await proposer.GetFromJsonAsync<AdministrationPage<SettingHistoryItem>>(settings + "/history"))!;
        Assert.Equal(digest, Assert.Single(history.Items).ResolutionSha256);
        using var download = await proposer.GetAsync(path + "/resolution");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/pdf", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("board-resolution.pdf", download.Content.Headers.ContentDisposition.FileName);
        Assert.True(download.Headers.CacheControl!.NoStore);
        Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());

        using var denied = await resident.GetAsync(path + "/resolution");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var crossTenant = await outsider.GetAsync(path + "/resolution");
        Assert.Equal(HttpStatusCode.Forbidden, crossTenant.StatusCode);
        using var wrongScope = await outsider.GetAsync(
            $"/api/v1/associations/{otherAdmin.Tenant}/settings/versions/{proposal.Id}/resolution");
        Assert.Equal(HttpStatusCode.NotFound, wrongScope.StatusCode);
        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var evidenceEvent = await context.AuditEvents.SingleAsync(x => x.Payload.Contains("settings.resolution_attached"));
        Assert.Contains(digest, evidenceEvent.Payload);
        Assert.DoesNotContain("synthetic board resolution", evidenceEvent.Payload);

        async Task AssertUploadStatusAsync(HttpClient client, byte[] content, HttpStatusCode expected)
        {
            using var response = await UploadAsync(client, content);
            Assert.Equal(expected, response.StatusCode);
        }

        async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content)
        {
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var request = new HttpRequestMessage(HttpMethod.Post, path + "/approval-with-resolution")
            {
                Content = new ByteArrayContent(content)
            };
            request.Content.Headers.ContentType = new("application/pdf");
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await client.SendAsync(request);
        }
    }

    [Fact]
    public async Task SettingsResolveHistoricalValuesAndRequireASecondOfficerBeforeSensitiveActivation()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var board = await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant);
        using var officer = board.Client;
        var path = $"/api/v1/associations/{admin.Tenant}/settings";
        const string fee = "payments.convenience_fee_enabled";
        const string grace = "billing.grace_days";
        var initial = (await administrator.GetFromJsonAsync<AssociationSettingsItem>(path))!;
        Assert.Equal("Lot", initial.Settings.Single(x => x.Key == "association.unit_label").Value.GetString());
        Assert.False(initial.Settings.Single(x => x.Key == fee).Value.GetBoolean());
        var boardView = (await officer.GetFromJsonAsync<AssociationSettingsItem>(path))!;
        Assert.False(boardView.CanManage);
        Assert.True(boardView.CanApprove);

        using var initialSnapshot = await PostAsync(administrator, path + "/snapshots", new { });
        Assert.Equal(HttpStatusCode.Created, initialSnapshot.StatusCode);
        var snapshot = (await initialSnapshot.Content.ReadFromJsonAsync<SettingSnapshotItem>())!;
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(administrator, path + "/security.officer_mfa_required",
            new { value = false, reason = "policy_change" }, HttpMethod.Put)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(administrator, path + "/" + grace,
            new { value = 61, reason = "policy_change" }, HttpMethod.Put)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(officer, path + "/" + grace,
            new { value = 10, reason = "policy_change" }, HttpMethod.Put)).StatusCode);
        var effectiveAt = app.Clock.Now.AddMinutes(2);
        using var scheduled = await PostAsync(administrator, path + "/" + grace,
            new { value = 10, reason = "routine_update", effectiveAt }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, scheduled.StatusCode);
        Assert.Equal("scheduled", (await scheduled.Content.ReadFromJsonAsync<SettingHistoryItem>())!.Status);
        using var proposed = await PostAsync(administrator, path + "/" + fee,
            new { value = true, reason = "board_decision", effectiveAt }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);
        var proposal = (await proposed.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        Assert.Equal("pending", proposal.Status);
        var pending = (await officer.GetFromJsonAsync<AdministrationPage<SettingHistoryItem>>(path + "/history?pendingOnly=true"))!;
        Assert.Equal(proposal.Id, Assert.Single(pending.Items).Id);
        var decision = path + $"/versions/{proposal.Id}/decision";
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(officer, decision, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(administrator, decision, new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(officer, decision, new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(officer, decision, new { approved = false })).StatusCode);

        var before = (await administrator.GetFromJsonAsync<AssociationSettingsItem>(path))!;
        Assert.False(before.Settings.Single(x => x.Key == fee).Value.GetBoolean());
        Assert.Equal(0, before.Settings.Single(x => x.Key == grace).Value.GetInt32());
        app.Clock.Now = effectiveAt;
        var after = (await administrator.GetFromJsonAsync<AssociationSettingsItem>(path))!;
        Assert.True(after.Settings.Single(x => x.Key == fee).Value.GetBoolean());
        Assert.Equal(10, after.Settings.Single(x => x.Key == grace).Value.GetInt32());
        var prior = Uri.EscapeDataString(effectiveAt.AddMinutes(-1).ToString("O"));
        var historical = (await administrator.GetFromJsonAsync<AssociationSettingsItem>(path + "?asOf=" + prior))!;
        Assert.False(historical.Settings.Single(x => x.Key == fee).Value.GetBoolean());
        var restored = (await administrator.GetFromJsonAsync<SettingSnapshotItem>(path + $"/snapshots/{snapshot.Id}"))!;
        Assert.False(restored.Settings.Single(x => x.Key == fee).Value.GetBoolean());
        Assert.Equal(0, restored.Settings.Single(x => x.Key == grace).Value.GetInt32());

        await using (var outsider = database.CreateContext(Guid.NewGuid()))
        await using (var outsiderTransaction = await outsider.Database.BeginTransactionAsync())
        {
            Assert.False(await outsider.SettingVersions.IgnoreQueryFilters().AnyAsync());
            Assert.False(await outsider.SettingDecisions.IgnoreQueryFilters().AnyAsync());
            Assert.False(await outsider.SettingSnapshots.IgnoreQueryFilters().AnyAsync());
        }

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var records = await context.AuditEvents.Where(x => x.Payload.Contains("settings.")).ToListAsync();
        Assert.Contains(records, x => x.Payload.Contains("settings.approved") && x.Payload.Contains(board.User.Id.ToString()));
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(
            "DELETE FROM komunidad.setting_versions"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task RolePermissionRequiresIndependentApprovalAndAppliesToCurrentSessionsOnlyInItsAssociation()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var board = await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant);
        using var officer = board.Client;
        var otherTenant = await GrantAsync(board.User, AssociationRole.BoardMember);
        var association = $"/api/v1/associations/{admin.Tenant:D}";
        var permissions = association + "/role-permissions";
        var audit = association + "/audit-events";
        var unconfigured = (await administrator.GetFromJsonAsync<AssociationRolePermissionsItem>(permissions))!;
        var defaults = unconfigured.Mappings.Single(x => x.Role == "BoardMember" && x.Permission == "audit.read");
        Assert.False(defaults.Granted);
        Assert.False(defaults.DefaultGranted);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync(audit)).StatusCode);

        var effectiveAt = DateTimeOffset.FromUnixTimeMilliseconds(app.Clock.Now.AddMinutes(2).ToUnixTimeMilliseconds());
        var change = new ChangeRolePermissionRequest("BoardMember", "audit.read", true, "board_decision", effectiveAt);
        using var fixedPermission = await PostAsync(administrator, permissions, change with { Permission = "users.manage" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, fixedPermission.StatusCode);
        using var proposal = await PostAsync(administrator, permissions, change, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposal.StatusCode);
        var revision = (await proposal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        Assert.Equal("pending", revision.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync(audit)).StatusCode);
        var decision = association + $"/settings/versions/{revision.Id:D}/decision";
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(administrator, decision, new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(officer, decision, new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync(audit)).StatusCode);

        app.Clock.Now = effectiveAt;
        Assert.Equal(HttpStatusCode.OK, (await officer.GetAsync(audit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync($"/api/v1/associations/{otherTenant:D}/audit-events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync(association + "/memberships")).StatusCode);
        var current = (await officer.GetFromJsonAsync<AssociationRolePermissionsItem>(permissions))!;
        var allowed = current.Mappings.Single(x => x.Role == "BoardMember");
        Assert.True(allowed.Granted);
        Assert.Equal(revision.Id, allowed.VersionId);

        using var removal = await PostAsync(administrator, permissions, change with { Granted = false, EffectiveAt = null }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, removal.StatusCode);
        var revoke = (await removal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(officer,
            association + $"/settings/versions/{revoke.Id:D}/decision", new { approved = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync(audit)).StatusCode);
        var events = (await administrator.GetFromJsonAsync<AuditPage>(audit))!;
        Assert.Contains(events.Items, x => x.CanonicalPayload.Contains("settings.approved") &&
            x.CanonicalPayload.Contains("role_permissions.board_member.audit.read"));
    }

    [Fact]
    public async Task DisabledUnitReadRoleCannotBorrowAnotherRolesPermissionForItsGrant()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var board = await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant);
        using var officer = board.Client;
        var member = await CreateUserAsync();
        await GrantAsync(member, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(member, AssociationRole.Resident, admin.Tenant);
        var path = $"/api/v1/associations/{admin.Tenant:D}";
        var owned = await CreateUnitAsync(administrator, path + "/units", "Owner grant");
        var rented = await CreateUnitAsync(administrator, path + "/units", "Resident grant");
        foreach (var (unit, role) in new[] { (owned, "Owner"), (rented, "Resident") })
        {
            using var granted = await PostAsync(administrator, path + $"/units/{unit.Id:D}/grants",
                new { UserId = member.Id, Role = role, EndsAt = app.Clock.Now.AddDays(1) });
            Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
        }
        using var browser = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(browser, member)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path + $"/units/{owned.Id:D}")).StatusCode);

        using var proposal = await PostAsync(administrator, path + "/role-permissions",
            new ChangeRolePermissionRequest("Owner", "unit.read", false, "board_decision", null), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposal.StatusCode);
        var revision = (await proposal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(officer,
            path + $"/settings/versions/{revision.Id:D}/decision", new { approved = true })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(path + $"/units/{owned.Id:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path + $"/units/{rented.Id:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await administrator.GetAsync(path + $"/units/{owned.Id:D}")).StatusCode);
    }

    [Fact]
    public async Task SettingsTemplateCopyRechecksSourceAndAppliesSelectedChangesWithExistingApprovals()
    {
        var target = await AdministratorAsync(AssociationRole.PropertyManager);
        using var manager = target.Client;
        var approver = await AdministratorAsync(AssociationRole.BoardMember, target.Tenant);
        using var board = approver.Client;
        var origin = await AdministratorAsync();
        using var sourceAdmin = origin.Client;
        await GrantAsync(approver.User, AssociationRole.BoardMember, origin.Tenant);
        var sourcePath = $"/api/v1/associations/{origin.Tenant:D}/settings";
        var targetPath = $"/api/v1/associations/{target.Tenant:D}/settings";
        const string grace = "billing.grace_days";
        const string fee = "payments.convenience_fee_enabled";

        using var builtin = await PostAsync(manager, targetPath + "/templates/preview", new { template = "condominium" });
        Assert.Equal(HttpStatusCode.OK, builtin.StatusCode);
        var preset = (await builtin.Content.ReadFromJsonAsync<SettingsTemplatePreview>())!;
        Assert.Equal("Unit", Assert.Single(preset.Changes).Value.GetString());
        var selector = new SettingsTemplateSource(null, origin.Tenant);
        using var denied = await PostAsync(manager, targetPath + "/templates/preview", selector);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await GrantAsync(target.User, AssociationRole.PropertyManager, origin.Tenant);

        Assert.Equal(HttpStatusCode.Created, (await PostAsync(sourceAdmin, sourcePath + "/" + grace,
            new { value = 12, reason = "board_decision" }, HttpMethod.Put)).StatusCode);
        var sourceProposal = await ProposeFeeAsync(sourceAdmin, sourcePath, true);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(board, sourcePath + $"/versions/{sourceProposal.Id:D}/decision",
            new { approved = true })).StatusCode);
        var preview = await PreviewAsync();
        Assert.Equal(new[] { grace, fee }, preview.Changes.Select(x => x.Key));
        var request = new CopySettingsTemplateRequest(null, origin.Tenant, preview.ReviewToken, [grace, fee], "board_decision", null);

        Assert.Equal(HttpStatusCode.Created, (await PostAsync(sourceAdmin, sourcePath + "/" + grace,
            new { value = 15, reason = "board_decision" }, HttpMethod.Put)).StatusCode);
        using var stale = await PostAsync(manager, targetPath + "/templates/copy", request);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("settings.template_review_changed", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        request = request with { ReviewToken = (await PreviewAsync()).ReviewToken };

        var targetProposal = await ProposeFeeAsync(manager, targetPath, false);
        using var conflict = await PostAsync(manager, targetPath + "/templates/copy", request);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("settings.template_conflicting_change", (await conflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, (await SettingAsync(grace)).GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(board, targetPath + $"/versions/{targetProposal.Id:D}/decision",
            new { approved = false })).StatusCode);

        using var copy = await PostAsync(manager, targetPath + "/templates/copy", request);
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        var versions = (await copy.Content.ReadFromJsonAsync<SettingHistoryItem[]>())!;
        Assert.Equal("approved", versions.Single(x => x.Key == grace).Status);
        var pending = versions.Single(x => x.Key == fee);
        Assert.Equal("pending", pending.Status);
        Assert.Equal(15, (await SettingAsync(grace)).GetInt32());
        Assert.False((await SettingAsync(fee)).GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(board, targetPath + $"/versions/{pending.Id:D}/decision",
            new { approved = true })).StatusCode);
        Assert.True((await SettingAsync(fee)).GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(manager, targetPath + "/templates/copy", request)).StatusCode);

        var notice = (await manager.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        app.Services.GetRequiredService<IConfiguration>()["Privacy:RequireAcknowledgment"] = "true";
        var acknowledgment = new { notice.Version, notice.Hash };
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(manager,
            $"/api/v1/associations/{target.Tenant:D}/privacy-notice/acknowledge", acknowledgment)).StatusCode);
        using var missingNotice = await PostAsync(manager, targetPath + "/templates/preview", selector);
        Assert.Equal(HttpStatusCode.Forbidden, missingNotice.StatusCode);
        Assert.Equal("settings.template_source_notice_required",
            (await missingNotice.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(manager,
            $"/api/v1/associations/{origin.Tenant:D}/privacy-notice/acknowledge", acknowledgment)).StatusCode);
        Assert.Empty((await PreviewAsync()).Changes);

        async Task<SettingsTemplatePreview> PreviewAsync()
        {
            using var reply = await PostAsync(manager, targetPath + "/templates/preview", selector);
            Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
            return (await reply.Content.ReadFromJsonAsync<SettingsTemplatePreview>())!;
        }

        async Task<JsonElement> SettingAsync(string key)
            => (await manager.GetFromJsonAsync<AssociationSettingsItem>(targetPath))!.Settings.Single(x => x.Key == key).Value;

        static async Task<SettingHistoryItem> ProposeFeeAsync(HttpClient browser, string path, bool value)
        {
            using var proposal = await PostAsync(browser, path + "/" + fee, new { value, reason = "board_decision" }, HttpMethod.Put);
            Assert.Equal(HttpStatusCode.Created, proposal.StatusCode);
            return (await proposal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        }
    }

    [Fact]
    public async Task WorkspaceReportsOnlyTheCurrentAssociationsOfficerCapabilities()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var board = await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant);
        using var boardMember = board.Client;
        var auditor = await AdministratorAsync(AssociationRole.AuditCommittee, admin.Tenant);
        using var auditMember = auditor.Client;
        var path = $"/api/v1/associations/{admin.Tenant:D}/workspace";

        var manager = (await administrator.GetFromJsonAsync<AssociationWorkspace>(path))!;
        Assert.True(manager.CanManageMembers && manager.CanManageUnits && manager.CanManageTurnover);
        Assert.True(manager.CanReadSettings && manager.CanApproveSettings && manager.CanReadAudit);
        Assert.Contains("Owner", manager.ManageableRoles);
        var boardAccess = (await boardMember.GetFromJsonAsync<AssociationWorkspace>(path))!;
        Assert.True(boardAccess.CanReadSettings && boardAccess.CanApproveSettings);
        Assert.False(boardAccess.CanManageMembers || boardAccess.CanManageTurnover || boardAccess.CanReadAudit);
        var auditAccess = (await auditMember.GetFromJsonAsync<AssociationWorkspace>(path))!;
        Assert.True(auditAccess.CanReadAudit);
        Assert.False(auditAccess.CanReadSettings || auditAccess.CanApproveSettings || auditAccess.CanManageMembers);
        Assert.Equal(new[] { "AuditCommittee" }, auditAccess.Roles);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await auditMember.GetAsync($"/api/v1/associations/{Guid.NewGuid():D}/workspace")).StatusCode);
    }

    [Fact]
    public async Task PrivacyRequestsProtectPrivateTextAndShowOutcomesOnlyToTheirRequester()
    {
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        var owner = await CreateUserAsync();
        var resident = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(resident, AssociationRole.Resident, admin.Tenant);
        using var requester = app.Browser();
        using var otherRequester = app.Browser();
        using var ownerLogin = await LoginAsync(requester, owner);
        using var residentLogin = await LoginAsync(otherRequester, resident);
        Assert.Equal(HttpStatusCode.NoContent, ownerLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, residentLogin.StatusCode);

        var association = $"/api/v1/associations/{admin.Tenant}";
        var path = association + "/privacy-requests";
        var request = new SubmitPrivacyRequest(Guid.NewGuid(), "Correction", "Synthetic private request text.");
        var response = new ClosePrivacyRequest("Resolved", "Synthetic private answer.");
        var workspace = (await otherRequester.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(workspace.CanSubmitPrivacyRequests);
        Assert.False(workspace.CanReviewPrivacyRequests);
        Assert.Empty((await requester.GetFromJsonAsync<PrivacyRequestPage>(path))!.Items);
        using var invalid = await PostAsync(requester, path, request with { Kind = "Unknown" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var created = await PostAsync(requester, path, request);
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        using var retry = await PostAsync(requester, path, request);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using var conflict = await PostAsync(requester, path, request with { Details = "Different request" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var ownHistory = await requester.GetAsync(path);
        Assert.True(ownHistory.Headers.CacheControl?.NoStore);
        var openItem = Assert.Single((await ownHistory.Content.ReadFromJsonAsync<PrivacyRequestPage>())!.Items);
        Assert.Null(openItem.RequesterId);
        Assert.Equal(request.Details, openItem.Details);
        Assert.Null(openItem.ClosedAt);
        Assert.Empty((await otherRequester.GetFromJsonAsync<PrivacyRequestPage>(path))!.Items);
        using var otherOwnRequest = await PostAsync(otherRequester, path,
            new SubmitPrivacyRequest(Guid.NewGuid(), "Export", "Please contact me about an export."));
        Assert.Equal(HttpStatusCode.NoContent, otherOwnRequest.StatusCode);
        using var unauthorizedQueue = await board.GetAsync(path + "/review");
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedQueue.StatusCode);
        using var otherAssociation = await requester.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/privacy-requests");
        Assert.Equal(HttpStatusCode.Forbidden, otherAssociation.StatusCode);
        var queue = (await officer.GetFromJsonAsync<PrivacyRequestPage>(path + "/review"))!;
        Assert.Equal(owner.Id, Assert.Single(queue.Items, item => item.Id == request.Id).RequesterId);

        var closure = path + $"/review/{request.Id}/close";
        using var residentClose = await PostAsync(requester, closure, response);
        Assert.Equal(HttpStatusCode.Forbidden, residentClose.StatusCode);
        using var closed = await PostAsync(officer, closure, response);
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        using var repeatedClose = await PostAsync(officer, closure, response);
        Assert.Equal(HttpStatusCode.NoContent, repeatedClose.StatusCode);
        using var changedOutcome = await PostAsync(officer, closure, response with { Outcome = "Declined" });
        Assert.Equal(HttpStatusCode.Conflict, changedOutcome.StatusCode);
        Assert.DoesNotContain((await officer.GetFromJsonAsync<PrivacyRequestPage>(path + "/review"))!.Items, item => item.Id == request.Id);
        Assert.Contains((await officer.GetFromJsonAsync<PrivacyRequestPage>(path + "/review?openOnly=false"))!.Items, item => item.Id == request.Id);
        var outcome = Assert.Single((await requester.GetFromJsonAsync<PrivacyRequestPage>(path))!.Items);
        Assert.Equal(response.Response, outcome.Response);
        Assert.Equal("Resolved", outcome.Outcome);
        Assert.NotNull(outcome.ClosedAt);

        var options = new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.AppConnectionString).Options;
        await using (var residentDb = new KomunidadDbContext(options, new TenantScope(admin.Tenant), new AuditContext(resident.Id)))
        await using (var snapshot = await residentDb.Database.BeginTransactionAsync())
        {
            Assert.Equal(resident.Id, (await residentDb.PrivacyRequests.IgnoreQueryFilters().SingleAsync()).RequestedBy);
        }
        await using var db = new KomunidadDbContext(options, new TenantScope(admin.Tenant), new AuditContext(admin.User.Id));
        await using var transaction = await db.Database.BeginTransactionAsync();
        var saved = await db.PrivacyRequests.SingleAsync(item => item.Id == request.Id);
        Assert.DoesNotContain(request.Details!, saved.ProtectedDetails);
        Assert.DoesNotContain(response.Response!, saved.ProtectedResponse);
        var events = await db.AuditEvents.Where(item => item.Payload.Contains("\"privacy_request\"")).ToListAsync();
        Assert.Equal(3, events.Count);
        Assert.All(events, item =>
        {
            Assert.DoesNotContain(request.Details!, item.Payload);
            Assert.DoesNotContain(response.Response!, item.Payload);
        });
    }

    [Fact]
    public async Task GateRecordsOneExitAfterMidnightWithoutChangingTheEntry()
    {
        var date = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var checkInTime = new DateTimeOffset(date.ToDateTime(new TimeOnly(23, 58)), TimeSpan.FromHours(8)).ToUniversalTime();
        app.Clock.Now = checkInTime;
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var owner = await CreateUserAsync();
        var firstGuard = await CreateUserAsync();
        var secondGuard = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(firstGuard, AssociationRole.Guard, admin.Tenant);
        await GrantAsync(secondGuard, AssociationRole.Guard, admin.Tenant);
        using var host = app.Browser();
        using var entrance = app.Browser();
        using var departure = app.Browser();
        using var ownerLogin = await LoginAsync(host, owner);
        using var firstLogin = await LoginAsync(entrance, firstGuard);
        using var secondLogin = await LoginAsync(departure, secondGuard);
        Assert.Equal(HttpStatusCode.NoContent, ownerLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, firstLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, secondLogin.StatusCode);
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(officer, association + "/units", "EXIT-01");
        var grantPath = association + $"/units/{unit.Id}/grants";
        using var assigned = await PostAsync(officer, grantPath, new CreateUnitGrantRequest(owner.Id, "Owner", null));
        Assert.Equal(HttpStatusCode.Created, assigned.StatusCode);
        var grant = (await assigned.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        var passes = association + "/visitor-passes";
        var gate = association + "/gate";
        var pass = new CreateVisitorPass(Guid.NewGuid(), unit.Id, "Synthetic Checkout Guest", checkInTime.AddMinutes(-8), checkInTime.AddMinutes(2));
        using var issued = await PostAsync(host, passes, pass);
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        var token = (await issued.Content.ReadFromJsonAsync<CreatedVisitorPass>())!.Token!;
        var exitPath = gate + $"/entries/{pass.Id}/exit";
        var exit = new RecordGateExit(Guid.NewGuid());
        using var absent = await PostAsync(entrance, exitPath, exit);
        Assert.Equal(HttpStatusCode.Conflict, absent.StatusCode);
        using var entered = await PostAsync(entrance, gate + "/entries", new RecordGateEntry(pass.Id, Guid.NewGuid(), token));
        Assert.Equal(HttpStatusCode.OK, entered.StatusCode);
        Assert.Equal(checkInTime, (await entered.Content.ReadFromJsonAsync<GateEntryItem>())!.EnteredAt);

        app.Clock.Now = checkInTime.AddMinutes(5);
        using var revoked = await PostAsync(officer, grantPath + $"/{grant.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        var today = (await entrance.GetFromJsonAsync<GateEntryPage>(gate + "/entries"))!;
        Assert.Equal(date.AddDays(1), today.Date);
        Assert.Empty(today.Items);
        var inside = Assert.Single((await departure.GetFromJsonAsync<GateEntryPage>(gate + "/inside"))!.Items);
        Assert.Equal(pass.Id, inside.PassId);
        Assert.Null(inside.ExitedAt);
        using var denied = await PostAsync(host, exitPath, exit);
        using var wrongAssociation = await PostAsync(departure, $"/api/v1/associations/{Guid.NewGuid()}/gate/entries/{pass.Id}/exit", exit);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrongAssociation.StatusCode);

        var secondExit = new RecordGateExit(Guid.NewGuid());
        var responses = await Task.WhenAll(PostAsync(departure, exitPath, exit), PostAsync(entrance, exitPath, secondExit));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var recorded = (await (first.IsSuccessStatusCode ? first : second).Content.ReadFromJsonAsync<GateEntryItem>())!;
        Assert.Equal(checkInTime, recorded.EnteredAt);
        Assert.Equal(app.Clock.Now, recorded.ExitedAt);
        using var replay = await PostAsync(first.IsSuccessStatusCode ? departure : entrance, exitPath, first.IsSuccessStatusCode ? exit : secondExit);
        Assert.Equal(recorded, await replay.Content.ReadFromJsonAsync<GateEntryItem>());
        Assert.Empty((await departure.GetFromJsonAsync<GateEntryPage>(gate + "/inside"))!.Items);
        Assert.Equal(recorded, Assert.Single((await departure.GetFromJsonAsync<GateEntryPage>(gate + "/exits"))!.Items));
        var hostHistory = Assert.Single((await host.GetFromJsonAsync<VisitorPassPage>(passes))!.Items);
        Assert.Equal(recorded.ExitedAt, hostHistory.ExitedAt);
        Assert.Equal(checkInTime, hostHistory.EnteredAt);
        Assert.Null(hostHistory.Code);
        using var stillConsumed = await PostAsync(entrance, gate + "/validate", new CheckGatePass(token));
        Assert.Equal(HttpStatusCode.Conflict, stillConsumed.StatusCode);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var audit = await db.AuditEvents.SingleAsync(x => x.Payload.Contains("visitor_pass.exit_recorded"));
        Assert.DoesNotContain(pass.VisitorName!, audit.Payload);
        Assert.DoesNotContain(token, audit.Payload);
    }

    [Fact]
    public async Task DeveloperTeamInvitesAtomicallyAndRevokesOnlySelectedProjectAccess()
    {
        var lead = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var manager = lead.Client;
        var source = $"/api/v1/associations/{lead.Tenant}/developer-project";
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var first = new SaveDeveloperProject(Guid.NewGuid(), "Synthetic North project", "Liloan", "Subdivision", 60, 2, today.AddYears(2));
        var second = first with { Id = Guid.NewGuid(), Name = "Synthetic South project" };
        foreach (var project in new[] { first, second })
        {
            using var created = await PostAsync(manager, source, project);
            created.EnsureSuccessStatusCode();
        }
        app.Clock.Now = DateTimeOffset.UtcNow;
        const string team = "/api/v1/developer/team";
        const string portfolio = "/api/v1/developer/projects";
        var firstPath = $"/api/v1/associations/{first.Id}";
        var secondPath = $"/api/v1/associations/{second.Id}";
        var employee = await CreateUserAsync();
        var batch = new DeveloperTeamInviteRequest(employee.UserName!, "DeveloperCustomerCare", [first.Id, second.Id]);
        using var denied = await PostAsync(manager, team + "/invitations",
            batch with { Projects = [first.Id, Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff")] });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.All((await manager.GetFromJsonAsync<DeveloperTeamPortfolio>(team))!.Projects,
            project => Assert.Empty(project.Invitations));
        using var badRole = await PostAsync(manager, team + "/invitations", batch with { Role = "DeveloperRepresentative" });
        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);
        using var ordinaryInvitation = await PostAsync(manager, firstPath + "/invitations",
            new CreateInvitationRequest(employee.UserName!, batch.Role, null, app.Clock.Now.AddDays(2), null, "onboarding"));
        Assert.Equal(HttpStatusCode.Forbidden, ordinaryInvitation.StatusCode);

        using var issued = await PostAsync(manager, team + "/invitations", batch);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var invitations = (await issued.Content.ReadFromJsonAsync<DeveloperTeamInvitation[]>())!;
        Assert.Equal(2, invitations.Length);
        Assert.NotEqual(invitations[0].Token, invitations[1].Token);
        var beforeAccept = (await manager.GetFromJsonAsync<DeveloperTeamPortfolio>(team))!;
        Assert.All(beforeAccept.Projects, project => Assert.Equal(employee.UserName, Assert.Single(project.Invitations).Username));

        using var staff = app.Browser();
        using var loggedIn = await LoginAsync(staff, employee);
        loggedIn.EnsureSuccessStatusCode();
        var notice = (await staff.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        foreach (var invitation in invitations)
        {
            using var accepted = await PostAsync(staff, "/api/v1/invitations/accept?details=true",
                new AcceptInvitationRequest(invitation.TenantId, invitation.Id, invitation.Token, batch.Username, null, notice.Version));
            accepted.EnsureSuccessStatusCode();
            Assert.True((await accepted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requiresMfa").GetBoolean());
        }
        using var noMfa = await staff.GetAsync(firstPath + "/developer-project");
        Assert.Equal(HttpStatusCode.Forbidden, noMfa.StatusCode);
        using var setup = await PostAsync(staff, "/api/v1/auth/mfa/setup", new { password = Password });
        setup.EnsureSuccessStatusCode();
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        using var enabled = await PostAsync(staff, "/api/v1/auth/mfa/enable", new { code = Totp(key) });
        enabled.EnsureSuccessStatusCode();
        var staffPortfolio = (await staff.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!;
        Assert.False(staffPortfolio.CanManageTeam);
        Assert.Empty(staffPortfolio.Sources);
        Assert.Equal(2, staffPortfolio.Projects.Count);
        Assert.All(staffPortfolio.Projects, project =>
        {
            Assert.False(project.Details!.CanEdit);
            Assert.False(project.Details.CanReadCollections);
            Assert.Null(project.AssignedTeam);
        });
        var staffOverview = (await staff.GetFromJsonAsync<DeveloperProjectItem>(firstPath + "/developer-project"))!;
        Assert.Equal(2, staffOverview.Details!.TeamCount);
        Assert.Null(staffOverview.AssignedTeam);
        var staffWorkspace = (await staff.GetFromJsonAsync<AssociationWorkspace>(firstPath + "/workspace"))!;
        Assert.False(staffWorkspace.CanManageUnits);
        Assert.False(staffWorkspace.CanReadFinanceDashboard);
        using var staffUnits = await staff.GetAsync(firstPath + "/units");
        Assert.Equal(HttpStatusCode.Forbidden, staffUnits.StatusCode);
        var leadOverview = (await manager.GetFromJsonAsync<DeveloperProjectItem>(firstPath + "/developer-project"))!;
        var staffMember = Assert.Single(leadOverview.AssignedTeam!, row => row.Username == batch.Username);
        Assert.Equal([nameof(AssociationRole.DeveloperCustomerCare)], staffMember.Roles);
        using var staffRoster = await staff.GetAsync(team);
        Assert.Equal(HttpStatusCode.Forbidden, staffRoster.StatusCode);
        using var unauthorizedBatch = await PostAsync(staff, team + "/invitations", batch);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedBatch.StatusCode);
        using var unauthorizedEdit = await PostAsync(staff, firstPath + "/developer-project", first with { Template = null, Revision = 0 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedEdit.StatusCode);
        var staffReadiness = (await staff.GetFromJsonAsync<DeveloperReadiness>(firstPath + "/developer-project/readiness"))!;
        Assert.False(staffReadiness.CanEdit);
        using var unauthorizedReadinessEdit = await PostAsync(staff, firstPath + "/developer-project/readiness/Election",
            new SaveDeveloperReadiness(true, "Election minutes", 0), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedReadinessEdit.StatusCode);

        var assignments = (await manager.GetFromJsonAsync<DeveloperTeamPortfolio>(team))!.Projects;
        foreach (var project in assignments)
        {
            var member = Assert.Single(project.Assignments, x => x.UserId == employee.Id);
            Assert.Equal("Active", member.Status);
            Assert.Equal(Assert.Single(project.Assignments, x => x.UserId == lead.User.Id).EndsAt, member.EndsAt);
            Assert.Empty(project.Invitations);
        }
        using var revoke = await PostAsync(manager, firstPath + $"/memberships/{employee.Id}/{batch.Role}/revoke", new { reason = "access_revoked" });
        revoke.EnsureSuccessStatusCode();
        using var noLongerAssigned = await staff.GetAsync(firstPath + "/developer-project");
        Assert.Equal(HttpStatusCode.Forbidden, noLongerAssigned.StatusCode);
        using var revokedReadiness = await staff.GetAsync(firstPath + "/developer-project/readiness");
        Assert.Equal(HttpStatusCode.Forbidden, revokedReadiness.StatusCode);
        Assert.Equal(second.Id, Assert.Single((await staff.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!.Projects).TenantId);
        Assert.Null((await staff.GetFromJsonAsync<DeveloperProjectItem>(secondPath + "/developer-project"))!.AssignedTeam);
        var firstOverview = (await manager.GetFromJsonAsync<DeveloperProjectItem>(firstPath + "/developer-project"))!;
        Assert.Single(firstOverview.AssignedTeam!);
        Assert.Equal(1, firstOverview.Details!.TeamCount);
        var secondOverview = (await manager.GetFromJsonAsync<DeveloperProjectItem>(secondPath + "/developer-project"))!;
        Assert.Contains(secondOverview.AssignedTeam!, row => row.Username == batch.Username);
        var updated = (await manager.GetFromJsonAsync<DeveloperTeamPortfolio>(team))!.Projects;
        Assert.Equal("Revoked", updated.Single(x => x.TenantId == first.Id).Assignments.Single(x => x.UserId == employee.Id).Status);
        Assert.Equal("Active", updated.Single(x => x.TenantId == second.Id).Assignments.Single(x => x.UserId == employee.Id).Status);

        using var reinvite = await PostAsync(manager, team + "/invitations", batch with { Projects = [first.Id] });
        var replacement = Assert.Single((await reinvite.Content.ReadFromJsonAsync<DeveloperTeamInvitation[]>())!);
        using var cancel = await PostAsync(manager, firstPath + $"/invitations/{replacement.Id}/revoke", new { });
        cancel.EnsureSuccessStatusCode();
        using var canceled = await PostAsync(staff, "/api/v1/invitations/accept",
            new AcceptInvitationRequest(first.Id, replacement.Id, replacement.Token, batch.Username, null, notice.Version));
        Assert.Equal(HttpStatusCode.BadRequest, canceled.StatusCode);
        await using var scope = database.CreateContext(first.Id);
        await using var transaction = await scope.Database.BeginTransactionAsync();
        var audit = await scope.AuditEvents.Select(x => x.Payload).ToListAsync();
        Assert.Contains(audit, payload => payload.Contains("membership.revoked") || payload.Contains("membership.update"));
        Assert.All(audit, payload => Assert.DoesNotContain(replacement.Token, payload));
    }

    [Fact]
    public async Task DeveloperProjectsProvisionSeparateAssociationsAndKeepProjectAccessScoped()
    {
        var developer = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var browser = developer.Client;
        var outsider = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var otherBrowser = outsider.Client;
        using var admin = (await AdministratorAsync(AssociationRole.AssociationAdmin, developer.Tenant)).Client;
        const string portfolio = "/api/v1/developer/projects";
        var source = $"/api/v1/associations/{developer.Tenant}/developer-project";
        var initial = (await browser.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!;
        Assert.Empty(initial.Projects);
        Assert.Equal(developer.Tenant, Assert.Single(initial.Sources).TenantId);
        using var nonDeveloper = await admin.GetAsync(portfolio);
        Assert.Equal(HttpStatusCode.Forbidden, nonDeveloper.StatusCode);

        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var subdivision = new SaveDeveloperProject(Guid.NewGuid(), "Synthetic Ridge", "Synthetic town", "Subdivision", 150, 2, today.AddYears(2));
        var condominium = subdivision with { Id = Guid.NewGuid(), Name = "Synthetic Residences", Template = "Condominium", PlannedUnits = 220 };
        using var wrongSource = await PostAsync(otherBrowser, source, subdivision);
        Assert.Equal(HttpStatusCode.Forbidden, wrongSource.StatusCode);
        using var invalid = await PostAsync(browser, source, subdivision with { PlannedUnits = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        foreach (var project in new[] { subdivision, condominium, subdivision })
        {
            using var created = await PostAsync(browser, source, project);
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        }
        app.Clock.Now = DateTimeOffset.UtcNow;
        using var collision = await PostAsync(browser, source, subdivision with { Id = outsider.Tenant });
        Assert.Equal(HttpStatusCode.Conflict, collision.StatusCode);
        var otherPortfolio = (await otherBrowser.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!;
        Assert.Empty(otherPortfolio.Projects);
        Assert.Equal(outsider.Tenant, Assert.Single(otherPortfolio.Sources).TenantId);

        var subdivisionPath = $"/api/v1/associations/{subdivision.Id}";
        var condominiumPath = $"/api/v1/associations/{condominium.Id}";
        var projectPath = subdivisionPath + "/developer-project";
        using var nested = await PostAsync(browser, projectPath, subdivision with { Id = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, nested.StatusCode);
        using var intruder = await otherBrowser.GetAsync(projectPath);
        Assert.Equal(HttpStatusCode.Forbidden, intruder.StatusCode);
        var workspace = (await browser.GetFromJsonAsync<AssociationWorkspace>(subdivisionPath + "/workspace"))!;
        Assert.True(workspace.HasDeveloperProject);
        Assert.Equal("Hoa", workspace.AssociationType);
        var settings = (await browser.GetFromJsonAsync<AssociationSettingsItem>(condominiumPath + "/settings"))!;
        Assert.Equal("Unit", settings.Settings.Single(x => x.Key == "association.unit_label").Value.GetString());
        Assert.Equal(await ReadTermAsync(developer.Tenant), await ReadTermAsync(subdivision.Id));

        var unit = await CreateUnitAsync(browser, subdivisionPath + "/units", "PROJECT-01");
        using var occupancy = await PostAsync(browser, subdivisionPath + $"/units/{unit.Id}/occupancies",
            new CreateOccupancyRequest("Tenant", today, today.AddYears(1), "Synthetic occupant", "Individual", null));
        occupancy.EnsureSuccessStatusCode();
        var raised = (await browser.GetFromJsonAsync<DeveloperProjectItem>(projectPath))!.Details!;
        Assert.Equal(new DeveloperProjectDetails(subdivision.Town!, 150, 2, subdivision.TargetTurnover,
            "Selling", 0, 1, 1, null, 1), raised);

        var change = subdivision with { Name = "Renamed Ridge", Template = null, PlannedUnits = 160, Revision = 0, Stage = "FirstMoveIns" };
        using var saved = await PostAsync(browser, projectPath, change, HttpMethod.Put);
        saved.EnsureSuccessStatusCode();
        using var afterRetry = await PostAsync(browser, projectPath, change, HttpMethod.Put);
        afterRetry.EnsureSuccessStatusCode();
        using var badStage = await PostAsync(browser, projectPath, change with { Stage = "TurnedOver", Revision = 1 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, badStage.StatusCode);
        using var stale = await PostAsync(browser, projectPath, change with { Town = "Different town" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var rows = (await browser.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!.Projects;
        Assert.Equal(2, rows.Count);
        var updated = rows.Single(x => x.TenantId == subdivision.Id);
        Assert.Equal(change.Name, updated.Name);
        Assert.Equal("FirstMoveIns", updated.Details!.Stage);
        Assert.Equal(160, updated.Details.PlannedUnits);
        Assert.Equal(0, rows.Single(x => x.TenantId == condominium.Id).Details!.RegisteredUnits);

        var readinessPath = projectPath + "/readiness";
        var checklist = (await browser.GetFromJsonAsync<DeveloperReadiness>(readinessPath))!;
        Assert.True(checklist.CanEdit);
        Assert.Equal(9, checklist.Items.Count);
        Assert.Equal(0, checklist.Completion);
        Assert.True(checklist.DaysToTurnover > 0);
        using var outsiderReadiness = await otherBrowser.GetAsync(readinessPath);
        Assert.Equal(HttpStatusCode.Forbidden, outsiderReadiness.StatusCode);
        var evidence = new SaveDeveloperReadiness(true, "Treasure office minutes 8", 0);
        using var missingEvidence = await PostAsync(browser, readinessPath + "/ReconciledRecords", evidence with { Evidence = " " }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, missingEvidence.StatusCode);
        using var ledgerOnly = await PostAsync(browser, readinessPath + "/UnsoldDues", evidence, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, ledgerOnly.StatusCode);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var done = await PostAsync(browser, readinessPath + "/ReconciledRecords", evidence, HttpMethod.Put);
            done.EnsureSuccessStatusCode();
        }
        using var staleReadiness = await PostAsync(browser, readinessPath + "/ReconciledRecords", evidence with { Evidence = "Different evidence" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, staleReadiness.StatusCode);
        checklist = (await browser.GetFromJsonAsync<DeveloperReadiness>(readinessPath))!;
        Assert.Equal(11, checklist.Completion);
        var completed = Assert.Single(checklist.Items, item => item.Completed);
        Assert.Equal(1, completed.Revision);
        Assert.Equal(evidence.Evidence, completed.Evidence);
        Assert.Equal(0, (await browser.GetFromJsonAsync<DeveloperReadiness>(condominiumPath + "/developer-project/readiness"))!.Completion);
        Assert.Equal(11, (await browser.GetFromJsonAsync<DeveloperProjectItem>(projectPath))!.Details!.Readiness);

        var notice = (await browser.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        app.Services.GetRequiredService<IConfiguration>()["Privacy:RequireAcknowledgment"] = "true";
        var locked = (await browser.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!;
        Assert.True(Assert.Single(locked.Sources).RequiresNotice);
        Assert.All(locked.Projects, row => Assert.Null(row.Details));
        using var checklistRequiresNotice = await browser.GetAsync(readinessPath);
        Assert.Equal(HttpStatusCode.Forbidden, checklistRequiresNotice.StatusCode);
        using var cannotCreate = await PostAsync(browser, source, subdivision with { Id = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, cannotCreate.StatusCode);
        using var acknowledged = await PostAsync(browser, subdivisionPath + "/privacy-notice/acknowledge", new { notice.Version, notice.Hash });
        acknowledged.EnsureSuccessStatusCode();
        var partial = (await browser.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!.Projects;
        Assert.NotNull(partial.Single(x => x.TenantId == subdivision.Id).Details);
        Assert.Null(partial.Single(x => x.TenantId == condominium.Id).Details);

        await using (var scope = database.CreateContext(subdivision.Id))
        await using (var transaction = await scope.Database.BeginTransactionAsync())
        {
            Assert.Single(await scope.AuditEvents.Where(x => x.Payload.Contains("developer_project.provisioned")).ToListAsync());
            Assert.Single(await scope.AuditEvents.Where(x => x.Payload.Contains("developer_project.updated")).ToListAsync());
            var readinessAudit = Assert.Single(await scope.AuditEvents.Where(x => x.Payload.Contains("developer_readiness.updated")).ToListAsync());
            Assert.DoesNotContain(evidence.Evidence!, readinessAudit.Payload, StringComparison.Ordinal);
            (await scope.Memberships.SingleAsync(x => x.UserId == developer.User.Id)).Revoke();
            await scope.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        Assert.Equal(condominium.Id, Assert.Single((await browser.GetFromJsonAsync<DeveloperProjectPortfolio>(portfolio))!.Projects).TenantId);

        async Task<DateTimeOffset?> ReadTermAsync(Guid tenant)
        {
            await using var scope = database.CreateContext(tenant);
            await using var transaction = await scope.Database.BeginTransactionAsync();
            return await scope.Memberships.Where(x => x.UserId == developer.User.Id && x.Role == AssociationRole.DeveloperRepresentative)
                .Select(x => x.EndsAt).SingleAsync();
        }
    }

    [Fact]
    public async Task PropertyPortfolioScopesFinanceAndWorkToCurrentManagedAssociations()
    {
        var manager = await AdministratorAsync(AssociationRole.PropertyManager);
        using var browser = manager.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, manager.Tenant)).Client;
        var condo = Guid.NewGuid();
        await using (var scoped = database.CreateContext(condo))
        await using (var transaction = await scoped.Database.BeginTransactionAsync())
        {
            scoped.Associations.Add(new Association(condo, "Synthetic condominium", AssociationType.Condominium));
            await scoped.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await GrantAsync(manager.User, AssociationRole.PropertyManager, condo);
        var otherRole = await GrantAsync(manager.User, AssociationRole.AssociationAdmin);
        var expired = await GrantAsync(manager.User, AssociationRole.PropertyManager, endsAt: app.Clock.Now.AddHours(-1));
        var incomplete = await CreateUserAsync();
        await GrantAsync(incomplete, AssociationRole.PropertyManager, condo);
        using var withoutMfa = app.Browser();
        using var incompleteLogin = await LoginAsync(withoutMfa, incomplete);
        incompleteLogin.EnsureSuccessStatusCode();
        using var anonymous = app.Browser();
        const string portfolioPath = "/api/v1/associations/portfolio";
        using var unauthenticated = await anonymous.GetAsync(portfolioPath);
        using var unverified = await withoutMfa.GetAsync(portfolioPath);
        using var wrongRole = await treasurer.GetAsync(portfolioPath);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrongRole.StatusCode);

        var hoaPath = $"/api/v1/associations/{manager.Tenant}";
        var condoPath = $"/api/v1/associations/{condo}";
        var unpaid = await CreateUnitAsync(browser, hoaPath + "/units", "PORT-01");
        var paid = await CreateUnitAsync(browser, hoaPath + "/units", "PORT-02");
        await CreateUnitAsync(browser, hoaPath + "/units", "PORT-03");
        var condoUnit = await CreateUnitAsync(browser, condoPath + "/units", "CONDO-01");
        await CreateUnitAsync(browser, $"/api/v1/associations/{otherRole}/units", "EXCLUDED-01");
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        using var imported = await UploadWorkbookAsync(browser, hoaPath + $"/imports?asOf={today.AddDays(-1):yyyy-MM-dd}",
            Workbook((unpaid.Code, "20.00"), (paid.Code, "25.00")));
        imported.EnsureSuccessStatusCode();
        var openings = (await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(hoaPath + "/opening-balances"))!.Items;
        Assert.Equal(2, openings.Count);
        foreach (var entry in openings)
        {
            using var approved = await PostAsync(treasurer, hoaPath + $"/opening-balances/{entry.Id}/sign-off", new OpeningBalanceDecision(true, null));
            approved.EnsureSuccessStatusCode();
        }
        foreach (var (unit, amount) in new[] { (unpaid, 500), (paid, 2500) })
        {
            using var receipt = await PostAsync(browser, hoaPath + $"/units/{unit.Id}/payments",
                new PostOfficePaymentRequest(Guid.NewGuid(), amount, "Cash", null));
            receipt.EnsureSuccessStatusCode();
        }

        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, manager.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, owner);
        login.EnsureSuccessStatusCode();
        using var granted = await PostAsync(browser, hoaPath + $"/units/{paid.Id}/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        granted.EnsureSuccessStatusCode();
        var request = new SubmitMaintenanceRequest(Guid.NewGuid(), paid.Id, "Grounds", "Synthetic open ticket", null, null);
        var resolved = request with { Id = Guid.NewGuid(), Title = "Synthetic completed ticket" };
        foreach (var ticket in new[] { request, resolved })
        {
            using var filed = await PostAsync(resident, hoaPath + "/maintenance", ticket);
            filed.EnsureSuccessStatusCode();
        }
        var review = hoaPath + $"/maintenance/review/{resolved.Id}";
        using var work = await PostAsync(browser, review, new UpdateMaintenanceRequest(0, "InProgress", null));
        work.EnsureSuccessStatusCode();
        using var closed = await PostAsync(browser, review, new UpdateMaintenanceRequest(1, "Resolved", null));
        closed.EnsureSuccessStatusCode();

        var deadline = new SaveComplianceDeadline(Guid.NewGuid(), "Next synthetic filing", "Internal", "Property office",
            today.AddDays(4), 2, false, 0);
        foreach (var entry in new[] { deadline, deadline with { Id = Guid.NewGuid(), DueOn = today.AddDays(-1) } })
        {
            using var saved = await PostAsync(browser, hoaPath + "/compliance", entry, HttpMethod.Put);
            saved.EnsureSuccessStatusCode();
        }

        var expected = new PortfolioMetrics(3, 2, 1, 3000, 1500, 1, new PortfolioDeadline(deadline.Title!, deadline.DueOn));
        var condoAccessBefore = await CountAccessEventsAsync(condo);
        using var response = await browser.GetAsync(portfolioPath);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var portfolio = (await response.Content.ReadFromJsonAsync<PropertyPortfolio>())!;
        Assert.Equal(today, portfolio.AsOf);
        var hoa = portfolio.Associations.Single(x => x.TenantId == manager.Tenant);
        Assert.Equal(expected, hoa.Metrics);
        var condominium = portfolio.Associations.Single(x => x.TenantId == condo);
        Assert.Equal("Condominium", condominium.AssociationType);
        Assert.Equal(new PortfolioMetrics(1, 0, 0, 0, 0, 0, null), condominium.Metrics);
        Assert.Equal(2, portfolio.Associations.Count);
        Assert.DoesNotContain(portfolio.Associations, x => x.TenantId == expired || x.TenantId == otherRole);
        Assert.Equal(condoAccessBefore + 1, await CountAccessEventsAsync(condo));

        var homeUnits = condoPath + "/units/resident-home";
        using var officerHome = await browser.GetAsync(homeUnits);
        Assert.Equal(HttpStatusCode.Forbidden, officerHome.StatusCode);
        await GrantAsync(manager.User, AssociationRole.Owner, condo);
        var otherCondoUnit = await CreateUnitAsync(browser, condoPath + "/units", "CONDO-02");
        await using var condoHost = new AuthApplication(database);
        condoHost.Clock.Now = app.Clock.Now;
        using var condoAdmin = (await AdministratorAsync(AssociationRole.AssociationAdmin, condo, host: condoHost)).Client;
        using var condoGrant = await PostAsync(condoAdmin, condoPath + $"/units/{condoUnit.Id}/grants",
            new CreateUnitGrantRequest(manager.User.Id, "Owner", null));
        condoGrant.EnsureSuccessStatusCode();
        Assert.Equal(condoUnit.Id, Assert.Single((await browser.GetFromJsonAsync<AdministrationPage<UnitItem>>(homeUnits))!.Items).Id);
        var condoHome = (await browser.GetFromJsonAsync<ResidentHomeBalance>(condoPath + $"/units/{condoUnit.Id}/resident-home"))!;
        Assert.Equal(0, condoHome.BalanceCentavos);
        using var condoOtherHome = await browser.GetAsync(condoPath + $"/units/{otherCondoUnit.Id}/resident-home");
        Assert.Equal(HttpStatusCode.NotFound, condoOtherHome.StatusCode);
        var condoAccessAfter = await CountAccessEventsAsync(condo);

        var notice = (await browser.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        app.Services.GetRequiredService<IConfiguration>()["Privacy:RequireAcknowledgment"] = "true";
        Assert.All((await browser.GetFromJsonAsync<PropertyPortfolio>(portfolioPath))!.Associations, row => Assert.Null(row.Metrics));
        using var acknowledgment = await PostAsync(browser, hoaPath + "/privacy-notice/acknowledge", new { notice.Version, notice.Hash });
        acknowledgment.EnsureSuccessStatusCode();
        var partial = (await browser.GetFromJsonAsync<PropertyPortfolio>(portfolioPath))!.Associations;
        Assert.Equal(expected, partial.Single(x => x.TenantId == manager.Tenant).Metrics);
        Assert.Null(partial.Single(x => x.TenantId == condo).Metrics);
        Assert.Equal(condoAccessAfter, await CountAccessEventsAsync(condo));
        using var blockedWorkspace = await browser.GetAsync(condoPath + "/workspace");
        Assert.Equal(HttpStatusCode.Forbidden, blockedWorkspace.StatusCode);

        await using (var scoped = database.CreateContext(condo))
        await using (var transaction = await scoped.Database.BeginTransactionAsync())
        {
            (await scoped.Memberships.SingleAsync(x => x.UserId == manager.User.Id && x.Role == AssociationRole.PropertyManager)).Revoke();
            await scoped.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        Assert.Equal(manager.Tenant, Assert.Single((await browser.GetFromJsonAsync<PropertyPortfolio>(portfolioPath))!.Associations).TenantId);

        await using var configured = new AuthApplication(database)
        {
            HostConfiguration = new Dictionary<string, string?>
            {
                ["AllowedHosts"] = "managed.example.test",
                ["AssociationHosts:managed.example.test"] = manager.Tenant.ToString("D"),
            }
        };
        var boundManager = await CreateUserAsync();
        await GrantAsync(boundManager, AssociationRole.PropertyManager, manager.Tenant);
        using var bound = configured.Browser("managed.example.test");
        using var boundLogin = await LoginAsync(bound, boundManager);
        boundLogin.EnsureSuccessStatusCode();
        using var setup = await PostAsync(bound, "/api/v1/auth/mfa/setup", new { password = Password });
        setup.EnsureSuccessStatusCode();
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        using var verified = await PostAsync(bound, "/api/v1/auth/mfa/enable", new { code = Totp(key) });
        verified.EnsureSuccessStatusCode();
        using var boundPortfolio = await bound.GetAsync(portfolioPath);
        Assert.Equal(HttpStatusCode.Forbidden, boundPortfolio.StatusCode);
        Assert.NotNull(await bound.GetFromJsonAsync<AssociationWorkspace>(hoaPath + "/workspace"));

        async Task<int> CountAccessEventsAsync(Guid tenant)
        {
            await using var scoped = database.CreateContext(tenant);
            await using var transaction = await scoped.Database.BeginTransactionAsync();
            return await scoped.AuditEvents.CountAsync(x => x.Payload.Contains("tenant.access_granted"));
        }
    }

    [Fact]
    public async Task VendorEligibilityGatesNewMaintenanceAssignmentsAndRetainsCompletedJobs()
    {
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var otherTenant = await GrantAsync(admin.User, AssociationRole.AssociationAdmin);
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, owner);
        login.EnsureSuccessStatusCode();

        var root = $"/api/v1/associations/{admin.Tenant}";
        var vendors = root + "/vendors";
        var otherVendors = $"/api/v1/associations/{otherTenant}/vendors";
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var permit = new VendorDocument("Operating permit", true, true, today);
        var optional = new VendorDocument("Training certificate", false, true, today.AddDays(-2));
        var ready = new SaveVendorRequest(Guid.NewGuid(), "Synthetic Electric", "Electrical", 4.6m, true, 0, [permit, optional]);
        var overdue = ready with { Id = Guid.NewGuid(), Name = "Synthetic Plumbing", Documents = [permit with { ExpiresOn = today.AddDays(-2) }] };
        var unverified = ready with { Id = Guid.NewGuid(), Name = "Synthetic Grounds", Documents = [permit with { Verified = false }] };
        var foreign = ready with { Id = Guid.NewGuid(), Name = "Another Association Vendor" };
        foreach (var vendor in new[] { ready, overdue, unverified })
        {
            using var added = await PostAsync(officer, vendors, vendor);
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        }
        using var retry = await PostAsync(officer, vendors, ready);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using var otherAdded = await PostAsync(officer, otherVendors, foreign);
        otherAdded.EnsureSuccessStatusCode();
        using var forbiddenCreate = await PostAsync(treasurer, vendors, foreign);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCreate.StatusCode);
        using var forbiddenRead = await resident.GetAsync(vendors);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRead.StatusCode);

        var directory = (await treasurer.GetFromJsonAsync<VendorPage>(vendors))!.Items.ToDictionary(vendor => vendor.Id);
        Assert.Equal(3, directory.Count);
        Assert.True(directory[ready.Id].Eligible);
        Assert.Equal("Expiring", directory[ready.Id].Documents.First().Status);
        Assert.Equal("Expired", directory[ready.Id].Documents.Last().Status);
        Assert.False(directory[overdue.Id].Eligible);
        Assert.Equal("Expired", Assert.Single(directory[overdue.Id].Documents).Status);
        Assert.False(directory[unverified.Id].Eligible);
        Assert.Equal("Unverified", Assert.Single(directory[unverified.Id].Documents).Status);

        var unit = await CreateUnitAsync(officer, root + "/units", "VENDOR-01");
        using var grant = await PostAsync(officer, root + $"/units/{unit.Id}/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        grant.EnsureSuccessStatusCode();
        var requests = root + "/maintenance";
        var queue = requests + "/review";
        var first = new SubmitMaintenanceRequest(Guid.NewGuid(), unit.Id, "Streetlights", "Synthetic light repair", null, null);
        using var filed = await PostAsync(resident, requests, first);
        filed.EnsureSuccessStatusCode();
        Assert.Equal(ready.Id, Assert.Single((await officer.GetFromJsonAsync<MaintenancePage>(queue))!.Vendors).Id);
        var action = queue + $"/{first.Id}";
        foreach (var blocked in new[] { overdue.Id, unverified.Id, foreign.Id })
        {
            using var refused = await PostAsync(officer, action, new UpdateMaintenanceRequest(0, "InProgress", null, blocked));
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }
        using var conflictingAssignees = await PostAsync(officer, action, new UpdateMaintenanceRequest(0, "InProgress", admin.User.Id, ready.Id));
        Assert.Equal(HttpStatusCode.BadRequest, conflictingAssignees.StatusCode);
        using var assigned = await PostAsync(officer, action, new UpdateMaintenanceRequest(0, "InProgress", null, ready.Id));
        assigned.EnsureSuccessStatusCode();
        var history = Assert.Single((await resident.GetFromJsonAsync<MaintenancePage>(requests))!.Items);
        Assert.Equal(ready.Name, history.AssigneeName);
        Assert.Null(history.VendorId);

        var renewed = overdue with { Documents = [permit with { ExpiresOn = today.AddDays(60) }] };
        using var renewal = await PostAsync(officer, $"{vendors}/{overdue.Id}", renewed, HttpMethod.Put);
        renewal.EnsureSuccessStatusCode();
        var expired = ready with { Documents = [permit with { ExpiresOn = today.AddDays(-1) }] };
        using var expiration = await PostAsync(officer, $"{vendors}/{ready.Id}", expired, HttpMethod.Put);
        expiration.EnsureSuccessStatusCode();
        using var staleEdit = await PostAsync(officer, $"{vendors}/{ready.Id}", ready, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, staleEdit.StatusCode);

        var second = first with { Id = Guid.NewGuid(), Title = "Synthetic entrance light" };
        using var filedSecond = await PostAsync(resident, requests, second);
        filedSecond.EnsureSuccessStatusCode();
        Assert.Equal(overdue.Id, Assert.Single((await officer.GetFromJsonAsync<MaintenancePage>(queue))!.Vendors).Id);
        using var afterExpiry = await PostAsync(officer, queue + $"/{second.Id}", new UpdateMaintenanceRequest(0, "InProgress", null, ready.Id));
        Assert.Equal(HttpStatusCode.Conflict, afterExpiry.StatusCode);
        using var completed = await PostAsync(officer, action, new UpdateMaintenanceRequest(1, "Resolved", null, ready.Id));
        completed.EnsureSuccessStatusCode();
        var completedVendor = (await treasurer.GetFromJsonAsync<VendorPage>(vendors))!.Items.Single(item => item.Id == ready.Id);
        Assert.False(completedVendor.Eligible);
        Assert.Equal(1, completedVendor.CompletedJobs);

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(3, await context.AuditEvents.CountAsync(x => x.Payload.Contains("vendor.created")));
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("vendor.updated")));
        var audit = await context.AuditEvents.SingleAsync(x => x.Payload.Contains("maintenance_request.vendor_assignment_changed"));
        Assert.Contains(ready.Id.ToString(), audit.Payload);
        Assert.DoesNotContain(first.Title!, audit.Payload);
    }

    [Fact]
    public async Task MaintenanceRequestsKeepPhotosPrivateAndOnlyActiveStaffCanTriage()
    {
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        using var manager = (await AdministratorAsync(AssociationRole.PropertyManager, admin.Tenant)).Client;
        var staff = await CreateUserAsync();
        var owner = await CreateUserAsync();
        var renter = await CreateUserAsync();
        await GrantAsync(staff, AssociationRole.AdminStaff, admin.Tenant);
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(renter, AssociationRole.Resident, admin.Tenant);
        using var resident = app.Browser();
        using var otherResident = app.Browser();
        using var residentLogin = await LoginAsync(resident, owner);
        using var otherLogin = await LoginAsync(otherResident, renter);
        residentLogin.EnsureSuccessStatusCode();
        otherLogin.EnsureSuccessStatusCode();
        var root = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(officer, root + "/units", "REPAIR-01");
        var unitPath = root + $"/units/{unit.Id}";
        using var ownership = await PostAsync(officer, unitPath + "/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        ownership.EnsureSuccessStatusCode();
        using var residentGrant = await PostAsync(officer, unitPath + "/grants",
            new CreateUnitGrantRequest(renter.Id, "Resident", app.Clock.Now.AddDays(5)));
        residentGrant.EnsureSuccessStatusCode();
        var grant = (await residentGrant.Content.ReadFromJsonAsync<UnitGrantItem>())!;

        var path = root + "/maintenance";
        var queue = path + "/review";
        var photo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jC7sAAAAASUVORK5CYII=");
        var request = new SubmitMaintenanceRequest(Guid.NewGuid(), unit.Id, "Streetlights", "Synthetic broken light",
            "Near the synthetic entrance.", photo);
        using var invalidPhoto = await PostAsync(resident, path, request with { Photo = "<svg/>"u8.ToArray() });
        Assert.Equal(HttpStatusCode.BadRequest, invalidPhoto.StatusCode);
        using var unassignedUnit = await PostAsync(resident, path, request with { UnitId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, unassignedUnit.StatusCode);
        var choice = Assert.Single((await resident.GetFromJsonAsync<MaintenancePage>(path))!.Units);
        Assert.Equal(new MaintenanceChoice(unit.Id, "REPAIR-01"), choice);
        using var submitted = await PostAsync(resident, path, request);
        using var retried = await PostAsync(resident, path, request);
        Assert.Equal(HttpStatusCode.NoContent, submitted.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, retried.StatusCode);
        Assert.Empty((await otherResident.GetFromJsonAsync<MaintenancePage>(path))!.Items);

        var photoPath = $"/{request.Id}/photo";
        using var privatePhoto = await otherResident.GetAsync(path + photoPath);
        Assert.Equal(HttpStatusCode.NotFound, privatePhoto.StatusCode);
        using var ownerQueue = await resident.GetAsync(queue);
        Assert.Equal(HttpStatusCode.Forbidden, ownerQueue.StatusCode);
        using var wrongTenant = await manager.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/maintenance/review");
        Assert.Equal(HttpStatusCode.Forbidden, wrongTenant.StatusCode);
        using var staffPhoto = await manager.GetAsync(queue + photoPath);
        staffPhoto.EnsureSuccessStatusCode();
        Assert.True(staffPhoto.Headers.CacheControl?.NoStore);
        Assert.Equal("attachment", staffPhoto.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("image/png", staffPhoto.Content.Headers.ContentType?.MediaType);
        Assert.Equal(photo, await staffPhoto.Content.ReadAsByteArrayAsync());
        var board = (await manager.GetFromJsonAsync<MaintenancePage>(queue))!;
        Assert.Contains(board.Staff, person => person.Id == staff.Id && person.Label == staff.UserName);
        Assert.Equal("New", Assert.Single(board.Items).Status);

        var updatePath = queue + $"/{request.Id}";
        var inProgress = new UpdateMaintenanceRequest(0, "InProgress", staff.Id);
        using var invalidStep = await PostAsync(manager, updatePath, inProgress with { Status = "Resolved" });
        Assert.Equal(HttpStatusCode.Conflict, invalidStep.StatusCode);
        using var invalidStaff = await PostAsync(manager, updatePath, inProgress with { AssigneeId = renter.Id });
        Assert.Equal(HttpStatusCode.BadRequest, invalidStaff.StatusCode);
        using var changed = await PostAsync(manager, updatePath, inProgress);
        using var repeated = await PostAsync(manager, updatePath, inProgress);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeated.StatusCode);
        var progress = Assert.Single((await resident.GetFromJsonAsync<MaintenancePage>(path))!.Items);
        Assert.Equal("InProgress", progress.Status);
        Assert.Equal("Association staff", progress.AssigneeName);
        Assert.Null(progress.AssigneeId);
        Assert.True(progress.HasPhoto);
        Assert.Equal(request.Title, progress.Title);
        using var stale = await PostAsync(manager, updatePath, inProgress with { Status = "Resolved" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var resolved = await PostAsync(manager, updatePath, new UpdateMaintenanceRequest(progress.Revision, "Resolved", staff.Id));
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);
        Assert.Empty((await manager.GetFromJsonAsync<MaintenancePage>(queue))!.Items);
        Assert.Equal("Resolved", Assert.Single((await manager.GetFromJsonAsync<MaintenancePage>(queue + "?openOnly=false"))!.Items).Status);

        var tenantRequest = request with { Id = Guid.NewGuid(), Category = "Drainage", Title = "Synthetic drain blockage", Photo = null };
        using var unlinked = await PostAsync(otherResident, path, tenantRequest);
        Assert.Equal(HttpStatusCode.Forbidden, unlinked.StatusCode);
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        using var lease = await PostAsync(officer, unitPath + "/occupancies",
            new CreateOccupancyRequest("Tenant", today, today.AddDays(2), "Synthetic renter", "Individual", null));
        lease.EnsureSuccessStatusCode();
        var term = (await lease.Content.ReadFromJsonAsync<UnitOccupancyItem>())!;
        using var linked = await PostAsync(officer, unitPath + $"/occupancies/{term.Id}/resident-access",
            new LinkResidentGrantRequest(grant.Id), HttpMethod.Put);
        linked.EnsureSuccessStatusCode();
        using var tenantSubmitted = await PostAsync(otherResident, path, tenantRequest);
        Assert.Equal(HttpStatusCode.NoContent, tenantSubmitted.StatusCode);
        Assert.Equal(tenantRequest.Id, Assert.Single((await otherResident.GetFromJsonAsync<MaintenancePage>(path))!.Items).Id);
        Assert.Equal(request.Id, Assert.Single((await resident.GetFromJsonAsync<MaintenancePage>(path))!.Items).Id);

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var events = await context.AuditEvents.Where(x => x.Payload.Contains("maintenance_request.")).ToListAsync();
        Assert.Equal(4, events.Count);
        Assert.All(events, entry =>
        {
            Assert.DoesNotContain(request.Title!, entry.Payload);
            Assert.DoesNotContain(request.Details!, entry.Payload);
            Assert.DoesNotContain(Convert.ToBase64String(photo), entry.Payload);
        });
    }

    [Fact]
    public async Task GateRetentionRequiresApprovedPolicyAndKeepsOpenVisits()
    {
        var now = app.Clock.Now;
        var manila = TimeSpan.FromHours(8);
        var today = DateOnly.FromDateTime(now.ToOffset(manila).DateTime);
        app.Clock.Now = new DateTimeOffset(today.AddDays(-5).ToDateTime(new TimeOnly(12, 0)), manila).ToUniversalTime();
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var owner = await CreateUserAsync();
        var guardAccount = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(guardAccount, AssociationRole.Guard, admin.Tenant);
        using var host = app.Browser();
        using var guard = app.Browser();
        using var ownerLogin = await LoginAsync(host, owner);
        using var guardLogin = await LoginAsync(guard, guardAccount);
        ownerLogin.EnsureSuccessStatusCode();
        guardLogin.EnsureSuccessStatusCode();
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(officer, association + "/units", "RETENTION-01");
        using var assigned = await PostAsync(officer, association + $"/units/{unit.Id}/grants",
            new CreateUnitGrantRequest(owner.Id, "Owner", null));
        assigned.EnsureSuccessStatusCode();

        var gate = association + "/gate";
        var passes = association + "/visitor-passes";
        var visitTime = app.Clock.Now;
        async Task<Guid> IssueAsync(string name, bool enter = false, bool exit = false)
        {
            var id = Guid.NewGuid();
            using var issued = await PostAsync(host, passes,
                new CreateVisitorPass(id, unit.Id, name, visitTime.AddMinutes(-1), visitTime.AddMinutes(20)));
            Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
            if (enter)
            {
                var token = (await issued.Content.ReadFromJsonAsync<CreatedVisitorPass>())!.Token!;
                using var entered = await PostAsync(guard, gate + "/entries", new RecordGateEntry(id, Guid.NewGuid(), token));
                entered.EnsureSuccessStatusCode();
            }
            if (exit)
            {
                using var exited = await PostAsync(guard, gate + $"/entries/{id}/exit", new RecordGateExit(Guid.NewGuid()));
                exited.EnsureSuccessStatusCode();
            }
            return id;
        }

        var unused = await IssueAsync("Synthetic unused guest");
        var departed = await IssueAsync("Synthetic departed guest", enter: true, exit: true);
        var stillInside = await IssueAsync("Synthetic open guest", enter: true);
        var recentDeparture = await IssueAsync("Synthetic recent departure", enter: true);
        var settings = association + "/settings";
        using var proposal = await PostAsync(officer, settings + "/gate.retention_days",
            new { value = 1, reason = "policy_change" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposal.StatusCode);
        var policyId = (await proposal.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        app.Clock.Now = now;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        using var guardRelogin = await LoginAsync(guard, guardAccount);
        guardRelogin.EnsureSuccessStatusCode();
        using var recentExit = await PostAsync(guard, gate + $"/entries/{recentDeparture}/exit", new RecordGateExit(Guid.NewGuid()));
        recentExit.EnsureSuccessStatusCode();
        using var denied = await guard.GetAsync(settings + "/gate-retention-preview?days=1");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var invalid = await board.GetAsync(settings + "/gate-retention-preview?days=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var previewPath = settings + "/gate-retention-preview?days=1";
        var cutoff = new DateTimeOffset(today.AddDays(-1).ToDateTime(TimeOnly.MinValue), manila).ToUniversalTime();
        Assert.Equal(new GateRetentionPreview(cutoff, 2, 1, 1, 1),
            await board.GetFromJsonAsync<GateRetentionPreview>(previewPath));

        await using var context = database.CreateContext(admin.Tenant);
        var retention = new GateRetention(context);
        Assert.Equal(0, await retention.RunBatchAsync(CancellationToken.None));
        using var approval = await PostAsync(board, settings + $"/versions/{policyId}/decision", new { approved = true });
        approval.EnsureSuccessStatusCode();
        await using (var otherTenant = database.CreateContext(Guid.NewGuid()))
        {
            Assert.Equal(0, await new GateRetention(otherTenant).RunBatchAsync(CancellationToken.None));
        }
        await using (var direct = await context.Database.BeginTransactionAsync())
        {
            var blocked = await Assert.ThrowsAsync<PostgresException>(async () =>
                await context.Database.ExecuteSqlInterpolatedAsync(
                    $"DELETE FROM komunidad.visitor_passes WHERE tenant_id = {admin.Tenant} AND id = {stillInside}"));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, blocked.SqlState);
        }
        Assert.Equal(2, await retention.RunBatchAsync(CancellationToken.None));
        Assert.Equal(0, await retention.RunBatchAsync(CancellationToken.None));
        Assert.Equal(new GateRetentionPreview(cutoff, 0, 0, 0, 1),
            await board.GetFromJsonAsync<GateRetentionPreview>(previewPath));
        Assert.Equal(stillInside, Assert.Single((await guard.GetFromJsonAsync<GateEntryPage>(gate + "/inside"))!.Items).PassId);
        Assert.Equal(recentDeparture, Assert.Single((await guard.GetFromJsonAsync<GateEntryPage>(gate + "/exits"))!.Items).PassId);

        await using var transaction = await context.Database.BeginTransactionAsync();
        var audit = await context.AuditEvents.SingleAsync(x => x.Payload.Contains("gate_retention.applied"));
        Assert.Contains(policyId.ToString(), audit.Payload);
        Assert.Contains("passesRemoved", audit.Payload);
        Assert.DoesNotContain(unused.ToString(), audit.Payload);
        Assert.DoesNotContain(departed.ToString(), audit.Payload);
        Assert.DoesNotContain("Synthetic", audit.Payload);
    }

    [Fact]
    public async Task GateValidatesBothCredentialsAndConsumesPassOnceAcrossGuards()
    {
        var localDate = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        app.Clock.Now = new DateTimeOffset(localDate.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(8)).ToUniversalTime();
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var owner = await CreateUserAsync();
        var guardOne = await CreateUserAsync();
        var guardTwo = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(guardOne, AssociationRole.Guard, admin.Tenant);
        await GrantAsync(guardTwo, AssociationRole.Guard, admin.Tenant);
        using var host = app.Browser();
        using var guard = app.Browser();
        using var secondGuard = app.Browser();
        using var hostLogin = await LoginAsync(host, owner);
        using var firstLogin = await LoginAsync(guard, guardOne);
        using var secondLogin = await LoginAsync(secondGuard, guardTwo);
        Assert.Equal(HttpStatusCode.NoContent, hostLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, firstLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, secondLogin.StatusCode);
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(officer, association + "/units", "GATE-01");
        using var granted = await PostAsync(officer, association + $"/units/{unit.Id}/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
        var grant = (await granted.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        var passes = association + "/visitor-passes";
        var gate = association + "/gate";
        var workspace = (await guard.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(workspace.CanOperateGate);
        Assert.False(workspace.CanManageVisitorPasses || workspace.CanReadUnitStatements);

        async Task<(Guid Id, string Token, string Code)> IssueAsync(string name, DateTimeOffset starts, DateTimeOffset ends)
        {
            var id = Guid.NewGuid();
            using var created = await PostAsync(host, passes, new CreateVisitorPass(id, unit.Id, name, starts, ends));
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            var token = (await created.Content.ReadFromJsonAsync<CreatedVisitorPass>())!.Token!;
            var history = (await host.GetFromJsonAsync<VisitorPassPage>(passes))!;
            return (id, token, Assert.Single(history.Items, x => x.Id == id).Code!);
        }

        var now = app.Clock.Now;
        var pass = await IssueAsync("Synthetic Gate Guest", now.AddMinutes(-5), now.AddMinutes(40));
        using var denied = await PostAsync(host, gate + "/validate", new CheckGatePass(pass.Token));
        using var outside = await PostAsync(guard, $"/api/v1/associations/{Guid.NewGuid()}/gate/validate", new CheckGatePass(pass.Token));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        using var checkedQr = await PostAsync(guard, gate + "/validate", new CheckGatePass(pass.Token));
        using var checkedCode = await PostAsync(secondGuard, gate + "/validate", new CheckGatePass(pass.Code));
        var qr = (await checkedQr.Content.ReadFromJsonAsync<GatePassItem>())!;
        Assert.Equal(qr, await checkedCode.Content.ReadFromJsonAsync<GatePassItem>());
        Assert.Equal(new GatePassItem(pass.Id, "Synthetic Gate Guest", "GATE-01", now.AddMinutes(-5), now.AddMinutes(40), 1), qr);
        Assert.Empty((await guard.GetFromJsonAsync<GateEntryPage>(gate + "/entries"))!.Items);

        var firstRecord = new RecordGateEntry(pass.Id, Guid.NewGuid(), pass.Token);
        var secondRecord = new RecordGateEntry(pass.Id, Guid.NewGuid(), pass.Code);
        using var wrongPass = await PostAsync(guard, gate + "/entries", firstRecord with { PassId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, wrongPass.StatusCode);
        var concurrent = await Task.WhenAll(PostAsync(guard, gate + "/entries", firstRecord), PostAsync(secondGuard, gate + "/entries", secondRecord));
        using var first = concurrent[0];
        using var second = concurrent[1];
        Assert.Single(concurrent, result => result.StatusCode == HttpStatusCode.OK);
        Assert.Single(concurrent, result => result.StatusCode == HttpStatusCode.Conflict);
        var expected = await (first.IsSuccessStatusCode ? first : second).Content.ReadFromJsonAsync<GateEntryItem>();
        using var retry = await PostAsync(first.IsSuccessStatusCode ? guard : secondGuard, gate + "/entries",
            first.IsSuccessStatusCode ? firstRecord : secondRecord);
        Assert.Equal(expected, await retry.Content.ReadFromJsonAsync<GateEntryItem>());
        using var consumed = await PostAsync(guard, gate + "/validate", new CheckGatePass(pass.Code));
        Assert.Equal(HttpStatusCode.Conflict, consumed.StatusCode);
        var entries = (await guard.GetFromJsonAsync<GateEntryPage>(gate + "/entries"))!;
        Assert.Equal(localDate, entries.Date);
        Assert.Equal(expected, Assert.Single(entries.Items));
        var used = Assert.Single((await host.GetFromJsonAsync<VisitorPassPage>(passes))!.Items);
        Assert.Equal(expected!.EnteredAt, used.EnteredAt);
        Assert.Null(used.Code);

        var revoked = await IssueAsync("Revoked Guest", now.AddMinutes(-1), now.AddMinutes(20));
        using var priorCheck = await PostAsync(guard, gate + "/validate", new CheckGatePass(revoked.Token));
        Assert.Equal(HttpStatusCode.OK, priorCheck.StatusCode);
        using var cancel = await PostAsync(host, passes + $"/{revoked.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        using var staleCheck = await PostAsync(guard, gate + "/entries", new RecordGateEntry(revoked.Id, Guid.NewGuid(), revoked.Token));
        Assert.Equal(HttpStatusCode.Conflict, staleCheck.StatusCode);
        var scheduled = await IssueAsync("Scheduled Guest", now.AddMinutes(10), now.AddMinutes(20));
        using var early = await PostAsync(guard, gate + "/validate", new CheckGatePass(scheduled.Token));
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        var expiring = await IssueAsync("Expiring Guest", now.AddMinutes(-1), now.AddMinutes(1));
        app.Clock.Now = now.AddMinutes(2);
        using var late = await PostAsync(guard, gate + "/validate", new CheckGatePass(expiring.Code));
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        var formerUnit = await IssueAsync("Removed Unit Guest", now, now.AddMinutes(20));
        using var revokeGrant = await PostAsync(officer, association + $"/units/{unit.Id}/grants/{grant.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revokeGrant.StatusCode);
        using var noAccess = await PostAsync(guard, gate + "/validate", new CheckGatePass(formerUnit.Token));
        Assert.Equal(HttpStatusCode.Conflict, noAccess.StatusCode);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var audit = await db.AuditEvents.SingleAsync(x => x.Payload.Contains("visitor_pass.entry_recorded"));
        Assert.DoesNotContain("Synthetic Gate Guest", audit.Payload);
        Assert.DoesNotContain(pass.Token, audit.Payload);
    }

    [Fact]
    public async Task VisitorPassesRequireFullUnitAccessAndKeepTheQrTokenOutOfStorage()
    {
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var owner = await CreateUserAsync();
        var resident = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(resident, AssociationRole.Resident, admin.Tenant);
        using var host = app.Browser();
        using var tenant = app.Browser();
        using var hostLogin = await LoginAsync(host, owner);
        using var tenantLogin = await LoginAsync(tenant, resident);
        Assert.Equal(HttpStatusCode.NoContent, hostLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, tenantLogin.StatusCode);
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unitsPath = association + "/units";
        var unit = await CreateUnitAsync(officer, unitsPath, "VISITOR-01");
        var otherUnit = await CreateUnitAsync(officer, unitsPath, "VISITOR-02");
        var unitPath = unitsPath + $"/{unit.Id}";
        using var granted = await PostAsync(officer, unitPath + "/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
        var now = app.Clock.Now.ToOffset(TimeSpan.FromHours(8));
        var today = DateOnly.FromDateTime(now.DateTime);
        var visit = today.AddDays(1);
        var starts = new DateTimeOffset(visit.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(8));
        var path = association + "/visitor-passes";
        var request = new CreateVisitorPass(Guid.NewGuid(), unit.Id, "Synthetic Private Visitor", starts, starts.AddHours(2));
        var workspace = (await host.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(workspace.CanManageVisitorPasses);
        Assert.Equal(unit.Id, Assert.Single((await host.GetFromJsonAsync<VisitorPassPage>(path))!.Units).Id);
        Assert.Empty((await tenant.GetFromJsonAsync<VisitorPassPage>(path))!.Units);
        using var noHostRole = await PostAsync(officer, path, request);
        using var wrongUnit = await PostAsync(host, path, request with { UnitId = otherUnit.Id });
        using var expired = await PostAsync(host, path, request with { StartsAt = starts.AddDays(-2), EndsAt = starts.AddDays(-2).AddHours(2) });
        using var overnight = await PostAsync(host, path, request with { EndsAt = starts.AddDays(1) });
        Assert.Equal(HttpStatusCode.Forbidden, noHostRole.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrongUnit.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, overnight.StatusCode);
        using var issued = await PostAsync(host, path, request);
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.True(issued.Headers.CacheControl?.NoStore);
        var token = (await issued.Content.ReadFromJsonAsync<CreatedVisitorPass>())!.Token!;
        Assert.Matches("^[A-Za-z0-9_-]{22}$", token);
        using var retry = await PostAsync(host, path, request);
        Assert.Null((await retry.Content.ReadFromJsonAsync<CreatedVisitorPass>())!.Token);
        var ownPass = Assert.Single((await host.GetFromJsonAsync<VisitorPassPage>(path))!.Items);
        Assert.Matches("^[0-9]{6}$", ownPass.Code!);
        Assert.Equal(request.VisitorName, ownPass.VisitorName);
        Assert.Empty((await tenant.GetFromJsonAsync<VisitorPassPage>(path))!.Items);
        using var otherHostRevoke = await PostAsync(tenant, path + $"/{request.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NotFound, otherHostRevoke.StatusCode);

        using var residentGrant = await PostAsync(officer, unitPath + "/grants", new CreateUnitGrantRequest(resident.Id, "Resident", starts.AddDays(4)));
        var grant = (await residentGrant.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        using var lease = await PostAsync(officer, unitPath + "/occupancies",
            new CreateOccupancyRequest("Tenant", today, visit.AddDays(1), "Synthetic Resident", "Individual", null));
        var term = (await lease.Content.ReadFromJsonAsync<UnitOccupancyItem>())!;
        using var linked = await PostAsync(officer, unitPath + $"/occupancies/{term.Id}/resident-access", new LinkResidentGrantRequest(grant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, linked.StatusCode);
        using var afterLease = await PostAsync(tenant, path, request with { Id = Guid.NewGuid(), StartsAt = starts.AddDays(1), EndsAt = starts.AddDays(1).AddHours(2) });
        Assert.Equal(HttpStatusCode.Forbidden, afterLease.StatusCode);
        using var fromResident = await PostAsync(tenant, path, request with { Id = Guid.NewGuid(), VisitorName = "Another Private Visitor" });
        Assert.Equal(HttpStatusCode.OK, fromResident.StatusCode);
        var residentPass = Assert.Single((await tenant.GetFromJsonAsync<VisitorPassPage>(path))!.Items);
        Assert.NotEqual(ownPass.Code, residentPass.Code);

        using var revoked = await PostAsync(host, path + $"/{request.Id}/revoke", new { });
        using var revokeRetry = await PostAsync(host, path + $"/{request.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, revokeRetry.StatusCode);
        var historical = Assert.Single((await host.GetFromJsonAsync<VisitorPassPage>(path))!.Items);
        Assert.NotNull(historical.RevokedAt);
        Assert.Null(historical.Code);

        var options = new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.AppConnectionString).Options;
        await using var db = new KomunidadDbContext(options, new TenantScope(admin.Tenant), new AuditContext(owner.Id));
        await using var tx = await db.Database.BeginTransactionAsync();
        var stored = await db.VisitorPasses.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(request.Id, stored.Id);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token))), stored.TokenHash);
        Assert.DoesNotContain(token, stored.CodeProtected);
        Assert.DoesNotContain(request.VisitorName!, stored.VisitorNameProtected);
        Assert.NotEqual(ownPass.Code, stored.CodeProtected);
        var audit = await db.AuditEvents.Where(x => x.Payload.Contains("visitor_pass.")).ToListAsync();
        Assert.Equal(3, audit.Count);
        Assert.All(audit, x => { Assert.DoesNotContain(request.VisitorName!, x.Payload); Assert.DoesNotContain(token, x.Payload); });
    }

    [Fact]
    public async Task PrivacyEmailUsesOptInVerifiedContactsAndSendsGenericUpdatesAtMostOnce()
    {
        var config = app.Services.GetRequiredService<IConfiguration>();
        config["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        config["InvitationEmail:Host"] = "unused.example.test";
        config["InvitationEmail:From"] = "notices@example.test";
        var relay = (CaptureMail)app.MailTransport!;
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, owner);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var path = $"/api/v1/associations/{admin.Tenant}/privacy-requests";
        const string address = "r@example.test";
        using var challenge = await PostAsync(resident, path + "/email-contact/verify", new { email = address });
        Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
        var profile = $"/api/v1/associations/{admin.Tenant}/resident-profile";
        Assert.Null((await resident.GetFromJsonAsync<ResidentProfile>(profile))!.MaskedEmail);
        var code = relay.Body!.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
        var response = new ClosePrivacyRequest("Declined", "Sensitive private response");

        async Task<SubmitPrivacyRequest> PlaceAsync(bool optedIn)
        {
            var request = new SubmitPrivacyRequest(Guid.NewGuid(), "Correction", "Sensitive private request", optedIn);
            using var posted = await PostAsync(resident, path, request);
            Assert.Equal(HttpStatusCode.NoContent, posted.StatusCode);
            return request;
        }
        string ReviewUrl(Guid id, string action) => path + $"/review/{id}/{action}";
        async Task<string?> EmailStatusAsync(Guid id)
        {
            var review = (await officer.GetFromJsonAsync<PrivacyRequestPage>(path + "/review?openOnly=false"))!;
            return Assert.Single(review.Items, x => x.Id == id).EmailStatus;
        }

        var pending = await PlaceAsync(true);
        using var changedPreference = await PostAsync(resident, path, pending with { NotifyByEmail = false });
        Assert.Equal(HttpStatusCode.Conflict, changedPreference.StatusCode);
        using var closedBeforeVerification = await PostAsync(officer, ReviewUrl(pending.Id, "close"), response);
        Assert.Equal(HttpStatusCode.NoContent, closedBeforeVerification.StatusCode);
        Assert.Equal(1, relay.SentCount);
        Assert.Equal("NotAttempted", await EmailStatusAsync(pending.Id));
        using var noVerifiedEmail = await PostAsync(officer, ReviewUrl(pending.Id, "email"), new { });
        Assert.Equal("NoVerifiedEmail", (await noVerifiedEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        using var confirmed = await PostAsync(resident, path + "/email-contact/confirm", new { code });
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        using var maskedProfile = await resident.GetAsync(profile);
        Assert.Equal("•••@example.test", (await maskedProfile.Content.ReadFromJsonAsync<ResidentProfile>())!.MaskedEmail);
        Assert.DoesNotContain(address, await maskedProfile.Content.ReadAsStringAsync());
        using var residentDenied = await PostAsync(resident, ReviewUrl(pending.Id, "email"), new { });
        Assert.Equal(HttpStatusCode.Forbidden, residentDenied.StatusCode);
        using var recovered = await PostAsync(officer, ReviewUrl(pending.Id, "email"), new { });
        Assert.Equal("Submitted", (await recovered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var optedIn = await PlaceAsync(true);
        using var auto = await PostAsync(officer, ReviewUrl(optedIn.Id, "close"), response);
        Assert.Equal(HttpStatusCode.NoContent, auto.StatusCode);
        Assert.Equal("Submitted", await EmailStatusAsync(optedIn.Id));
        Assert.Equal(address, relay.Address);
        Assert.Equal("You have a KomunidadPH update", relay.Subject);
        Assert.Contains($"https://onboarding.example.test/onboarding/?association={admin.Tenant:D}", relay.Body);
        Assert.DoesNotContain(optedIn.Id.ToString(), relay.Body);
        Assert.DoesNotContain(optedIn.Details!, relay.Body);
        Assert.DoesNotContain(response.Response!, relay.Body);
        Assert.DoesNotContain(response.Outcome!, relay.Body);
        using var replayClose = await PostAsync(officer, ReviewUrl(optedIn.Id, "close"), response);
        using var replayEmail = await PostAsync(officer, ReviewUrl(optedIn.Id, "email"), new { });
        Assert.Equal(HttpStatusCode.NoContent, replayClose.StatusCode);
        Assert.Equal("Submitted", (await replayEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(3, relay.SentCount);

        var optedOut = await PlaceAsync(false);
        using var closedWithoutEmail = await PostAsync(officer, ReviewUrl(optedOut.Id, "close"), response);
        Assert.Equal(HttpStatusCode.NoContent, closedWithoutEmail.StatusCode);
        Assert.Null(await EmailStatusAsync(optedOut.Id));
        var uncertain = await PlaceAsync(true);
        relay.Fail = true;
        using var closedDespiteRelayError = await PostAsync(officer, ReviewUrl(uncertain.Id, "close"), response);
        Assert.Equal(HttpStatusCode.NoContent, closedDespiteRelayError.StatusCode);
        Assert.Equal("Unconfirmed", await EmailStatusAsync(uncertain.Id));
        using var uncertainReplay = await PostAsync(officer, ReviewUrl(uncertain.Id, "email"), new { });
        Assert.Equal("Unconfirmed", (await uncertainReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(4, relay.SentCount);
        var ownHistory = (await resident.GetFromJsonAsync<PrivacyRequestPage>(path))!;
        Assert.All(ownHistory.Items, x => Assert.Null(x.EmailStatus));
        Assert.Equal(response.Response, Assert.Single(ownHistory.Items, x => x.Id == uncertain.Id).Response);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.Where(x => x.Payload.Contains("privacy_request.email_")).ToListAsync();
        Assert.Equal(6, events.Count);
        Assert.All(events, x =>
        {
            Assert.DoesNotContain(address, x.Payload);
            Assert.DoesNotContain(optedIn.Details!, x.Payload);
            Assert.DoesNotContain(response.Response!, x.Payload);
        });
    }

    [Fact]
    public async Task ResidentMobileVerificationIsPrivateAndExpiresAfterLimitedAttempts()
    {
        var owner = await CreateUserAsync();
        var tenant = await GrantAsync(owner, AssociationRole.Owner);
        var secondTenant = await GrantAsync(owner, AssociationRole.Resident);
        var other = await CreateUserAsync();
        await GrantAsync(other, AssociationRole.Owner, tenant);
        var path = $"/api/v1/associations/{tenant}/resident-profile";
        var otherPath = $"/api/v1/associations/{secondTenant}/resident-profile";
        const string number = "+639170004821";
        using var unconfigured = app.Browser();
        using var loginDefault = await LoginAsync(unconfigured, owner);
        loginDefault.EnsureSuccessStatusCode();
        Assert.False((await unconfigured.GetFromJsonAsync<ResidentProfile>(path))!.MobileVerificationAvailable);
        using var unavailable = await PostAsync(unconfigured, path + "/mobile/verify", new { number });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);

        var transport = new CaptureSms();
        await using var configured = new AuthApplication(database) { SmsTransport = transport };
        configured.Clock.Now = app.Clock.Now;
        using var resident = configured.Browser();
        using var neighbor = configured.Browser();
        using var login = await LoginAsync(resident, owner);
        using var neighborLogin = await LoginAsync(neighbor, other);
        login.EnsureSuccessStatusCode();
        neighborLogin.EnsureSuccessStatusCode();

        async Task<ResidentMobileStatus> ReadAsync(HttpClient client, string profilePath)
            => (await client.GetFromJsonAsync<ResidentProfile>(profilePath))!.AssociationMobile!;
        async Task AssertRejectedAsync(HttpClient client, string profilePath, string code)
        {
            using var response = await PostAsync(client, profilePath + "/mobile/confirm", new { code });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var invalid = await PostAsync(resident, path + "/mobile/verify", new { number = "+63212345678" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var request = await PostAsync(resident, path + "/mobile/verify", new { number = "0917-000-4821" });
        request.EnsureSuccessStatusCode();
        Assert.Equal(number, transport.Number);
        var firstCode = transport.Code!;
        Assert.Matches("^[0-9]{8}$", firstCode);
        var reply = await request.Content.ReadAsStringAsync();
        Assert.DoesNotContain(firstCode, reply);
        Assert.DoesNotContain(number, reply);
        Assert.Equal(new ResidentMobileStatus(null, "••• 4821"), await ReadAsync(resident, path));
        await AssertRejectedAsync(resident, otherPath, firstCode);
        await AssertRejectedAsync(neighbor, path, firstCode);
        using var throttled = await PostAsync(resident, path + "/mobile/verify", new { number });
        Assert.Equal(HttpStatusCode.Conflict, throttled.StatusCode);
        using var confirmed = await PostAsync(resident, path + "/mobile/confirm", new { code = firstCode });
        confirmed.EnsureSuccessStatusCode();
        await AssertRejectedAsync(resident, path, firstCode);
        Assert.Equal(new ResidentMobileStatus("••• 4821", null), await ReadAsync(resident, path));
        Assert.Equal(new ResidentMobileStatus(null, null), await ReadAsync(resident, otherPath));

        var options = new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.AppConnectionString).Options;
        await using (var own = new KomunidadDbContext(options, new TenantScope(tenant), new AuditContext(owner.Id)))
        await using (var snapshot = await own.Database.BeginTransactionAsync())
        {
            var row = await own.ResidentMobileContacts.SingleAsync();
            Assert.NotEqual(number, row.VerifiedNumber);
            Assert.Null(row.ProtectedCodeHash);
        }
        await using (var unrelated = new KomunidadDbContext(options, new TenantScope(tenant), new AuditContext(other.Id)))
        await using (var snapshot = await unrelated.Database.BeginTransactionAsync())
        {
            Assert.Empty(await unrelated.ResidentMobileContacts.IgnoreQueryFilters().ToListAsync());
        }

        configured.Clock.Now = configured.Clock.Now.AddMinutes(1);
        transport.Submitted = false;
        using var replacement = await PostAsync(resident, path + "/mobile/verify", new { number = "+639180001234" });
        replacement.EnsureSuccessStatusCode();
        Assert.False((await replacement.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("submitted").GetBoolean());
        Assert.Equal(new ResidentMobileStatus("••• 4821", "••• 1234"), await ReadAsync(resident, path));
        var newCode = transport.Code!;
        var badCode = newCode == "00000000" ? "00000001" : "00000000";
        for (var index = 0; index < 5; index++) { await AssertRejectedAsync(resident, path, badCode); }
        await AssertRejectedAsync(resident, path, newCode);
        Assert.Equal(new ResidentMobileStatus("••• 4821", null), await ReadAsync(resident, path));

        configured.Clock.Now = configured.Clock.Now.AddMinutes(1);
        using var expiring = await PostAsync(resident, path + "/mobile/verify", new { number });
        expiring.EnsureSuccessStatusCode();
        configured.Clock.Now = configured.Clock.Now.AddMinutes(11);
        await AssertRejectedAsync(resident, path, transport.Code!);
        using var removed = await PostAsync(resident, path + "/mobile", new { }, HttpMethod.Delete);
        removed.EnsureSuccessStatusCode();
        Assert.Equal(new ResidentMobileStatus(null, null), await ReadAsync(resident, path));

        await using var audit = database.CreateContext(tenant);
        await using var read = await audit.Database.BeginTransactionAsync();
        var changes = await audit.AuditEvents.Where(row => row.Payload.Contains("resident_mobile.changed")).ToListAsync();
        Assert.Equal(7, changes.Count);
        Assert.All(changes, change =>
        {
            Assert.DoesNotContain(number, change.Payload);
            Assert.DoesNotContain(firstCode, change.Payload);
            Assert.DoesNotContain(newCode, change.Payload);
        });
    }

    private sealed class CaptureSms : IResidentSmsTransport
    {
        public bool Available { get; set; } = true;
        public bool Submitted { get; set; } = true;
        public string? Number { get; private set; }
        public string? Code { get; private set; }
        public List<(string Number, string Message)> Alerts { get; } = [];

        public Task<bool> SendVerificationAsync(string number, string code, CancellationToken ct)
        {
            Number = number;
            Code = code;
            return Task.FromResult(Submitted);
        }

        public Task<bool> SendAsync(string number, string message, CancellationToken ct)
        {
            lock (Alerts) { Alerts.Add((number, message)); }
            return Task.FromResult(Submitted);
        }
    }

    [Fact]
    public async Task ApprovedPrivacyExportsAreScopedToTheirRequesterAndExpire()
    {
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var owner = await CreateUserAsync();
        var neighbor = await CreateUserAsync();
        const string mobile = "+63 917 555 4821";
        await using (var identity = app.Services.CreateAsyncScope())
        {
            var accounts = identity.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var account = (await accounts.FindByIdAsync(owner.Id.ToString()))!;
            account.PhoneNumber = mobile;
            account.PhoneNumberConfirmed = true;
            Assert.True((await accounts.UpdateAsync(account)).Succeeded);
        }
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(neighbor, AssociationRole.Owner, admin.Tenant);
        var external = await GrantAsync(owner, AssociationRole.Resident);
        using var requester = app.Browser();
        using var other = app.Browser();
        using var ownerLogin = await LoginAsync(requester, owner);
        using var neighborLogin = await LoginAsync(other, neighbor);
        Assert.Equal(HttpStatusCode.NoContent, ownerLogin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, neighborLogin.StatusCode);

        var association = $"/api/v1/associations/{admin.Tenant}";
        var path = association + "/privacy-requests";
        var profilePath = association + "/resident-profile";
        var consentPath = profilePath + "/consent";
        var unit = await CreateUnitAsync(officer, association + "/units", "EXPORT-1");
        var otherUnit = await CreateUnitAsync(officer, association + "/units", "EXPORT-2");
        var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVTsAAAAASUVORK5CYII=");
        async Task<Guid> SubmitDepositAsync(HttpClient client, Guid accountId, Guid unitId, string reference)
        {
            var unitPath = association + $"/units/{unitId}";
            using var granted = await PostAsync(officer, unitPath + "/grants", new CreateUnitGrantRequest(accountId, "Owner", null));
            Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
            using var deposit = await PostAsync(client, unitPath + "/bank-deposits",
                new SubmitBankDepositRequest(Guid.NewGuid(), 675, "BPI", reference, image));
            Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);
            return (await deposit.Content.ReadFromJsonAsync<BankDepositItem>())!.Id;
        }

        var ownDeposit = await SubmitDepositAsync(requester, owner.Id, unit.Id, "private-bank-reference");
        var otherDeposit = await SubmitDepositAsync(other, neighbor.Id, otherUnit.Id, "neighbor-bank-reference");
        using var ownProfile = await requester.GetAsync(profilePath);
        Assert.True(ownProfile.Headers.CacheControl?.NoStore);
        var profile = (await ownProfile.Content.ReadFromJsonAsync<ResidentProfile>())!;
        Assert.Equal(owner.UserName, profile.AccountName);
        Assert.Equal(["EXPORT-1"], profile.UnitCodes);
        Assert.Equal("••• 4821", profile.MaskedMobile);
        Assert.DoesNotContain(mobile, await ownProfile.Content.ReadAsStringAsync());
        Assert.False(profile.CommunityUpdates);
        using var staffProfile = await officer.GetAsync(profilePath);
        Assert.Equal(HttpStatusCode.Forbidden, staffProfile.StatusCode);
        using var staffUpdate = await PostAsync(officer, consentPath, new { communityUpdates = true }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Forbidden, staffUpdate.StatusCode);
        using var unspecified = await PostAsync(requester, consentPath, new { }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, unspecified.StatusCode);
        using var optIn = await PostAsync(requester, consentPath, new { communityUpdates = true }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, optIn.StatusCode);
        using var replay = await PostAsync(requester, consentPath, new { communityUpdates = true }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.True((await requester.GetFromJsonAsync<ResidentProfile>(profilePath))!.CommunityUpdates);
        var neighborProfile = (await other.GetFromJsonAsync<ResidentProfile>(profilePath))!;
        Assert.Equal(["EXPORT-2"], neighborProfile.UnitCodes);
        Assert.Null(neighborProfile.MaskedMobile);
        Assert.False(neighborProfile.CommunityUpdates);
        var otherAssociationProfile = (await requester.GetFromJsonAsync<ResidentProfile>($"/api/v1/associations/{external}/resident-profile"))!;
        Assert.Empty(otherAssociationProfile.UnitCodes);
        Assert.False(otherAssociationProfile.CommunityUpdates);
        var request = new SubmitPrivacyRequest(Guid.NewGuid(), "Export", "Sensitive request narrative");
        var approval = new ClosePrivacyRequest("Resolved", "Sensitive officer response", ApproveExport: true);
        using var submitted = await PostAsync(requester, path, request);
        Assert.Equal(HttpStatusCode.NoContent, submitted.StatusCode);
        var download = path + $"/{request.Id}/export";
        using var openExport = await PostAsync(requester, download, new { });
        Assert.Equal(HttpStatusCode.Conflict, openExport.StatusCode);

        var manual = request with { Id = Guid.NewGuid() };
        using var submittedManual = await PostAsync(requester, path, manual);
        Assert.Equal(HttpStatusCode.NoContent, submittedManual.StatusCode);
        using var manualClosure = await PostAsync(officer, path + $"/review/{manual.Id}/close", new { approval.Outcome, approval.Response });
        Assert.Equal(HttpStatusCode.NoContent, manualClosure.StatusCode);
        using var manualDownload = await PostAsync(requester, path + $"/{manual.Id}/export", new { });
        Assert.Equal(HttpStatusCode.Conflict, manualDownload.StatusCode);

        var closure = path + $"/review/{request.Id}/close";
        using var invalid = await PostAsync(officer, closure, approval with { Outcome = "Declined" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var approved = await PostAsync(officer, closure, approval);
        Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        using var retry = await PostAsync(officer, closure, approval);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using var differentApproval = await PostAsync(officer, closure, approval with { ApproveExport = false });
        Assert.Equal(HttpStatusCode.Conflict, differentApproval.StatusCode);
        var items = (await requester.GetFromJsonAsync<PrivacyRequestPage>(path))!.Items;
        Assert.Equal(app.Clock.Now.AddDays(7), Assert.Single(items, x => x.Id == request.Id).ExportAvailableUntil!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Null(Assert.Single(items, x => x.Id == manual.Id).ExportAvailableUntil);

        using var outsider = await PostAsync(other, download, new { });
        using var staff = await PostAsync(officer, download, new { });
        using var wrongAssociation = await PostAsync(requester, $"/api/v1/associations/{external}/privacy-requests/{request.Id}/export", new { });
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, wrongAssociation.StatusCode);
        using var file = await PostAsync(requester, download, new { });
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.True(file.Headers.CacheControl?.NoStore);
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("komunidad-personal-data.json", file.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("application/json", file.Content.Headers.ContentType?.MediaType);
        var content = await file.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(content);
        var data = json.RootElement;
        Assert.Equal(1, data.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(owner.Id, data.GetProperty("accountId").GetGuid());
        Assert.Equal(admin.Tenant, data.GetProperty("association").GetProperty("id").GetGuid());
        Assert.Equal("Owner", Assert.Single(data.GetProperty("memberships").EnumerateArray()).GetProperty("role").GetString());
        Assert.Equal(unit.Id, Assert.Single(data.GetProperty("unitAccess").EnumerateArray()).GetProperty("unitId").GetGuid());
        Assert.Equal(ownDeposit, Assert.Single(data.GetProperty("depositSubmissions").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.True(data.GetProperty("communicationPreferences").GetProperty("communityUpdates").GetBoolean());
        Assert.DoesNotContain(otherDeposit.ToString(), content);
        Assert.DoesNotContain(otherUnit.Id.ToString(), content);
        Assert.DoesNotContain("private-bank-reference", content);
        Assert.DoesNotContain(request.Details!, content);
        Assert.DoesNotContain(approval.Response!, content);

        using var optOut = await PostAsync(requester, consentPath, new { communityUpdates = false }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, optOut.StatusCode);
        Assert.False((await requester.GetFromJsonAsync<ResidentProfile>(profilePath))!.CommunityUpdates);
        await using (var scoped = database.CreateContext(admin.Tenant))
        await using (var snapshot = await scoped.Database.BeginTransactionAsync())
        {
            var changes = await scoped.AuditEvents.Where(row => row.Payload.Contains("resident_consent.changed")).ToListAsync();
            Assert.Equal(2, changes.Count);
            Assert.All(changes, change => Assert.DoesNotContain(owner.UserName!, change.Payload));
        }

        app.Clock.Now = app.Clock.Now.AddDays(7);
        using var expiredClient = app.Browser();
        using var renewedLogin = await LoginAsync(expiredClient, owner);
        Assert.Equal(HttpStatusCode.NoContent, renewedLogin.StatusCode);
        using var expired = await PostAsync(expiredClient, download, new { });
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var audit = await db.AuditEvents.Where(x => x.Payload.Contains("privacy_request.export_generated")).SingleAsync();
        Assert.Contains(request.Id.ToString(), audit.Payload);
        Assert.DoesNotContain(ownDeposit.ToString(), audit.Payload);
    }

    [Fact]
    public async Task AnnouncementsArePrivateToTheAssociationAndEmergencyPostsRequireConfirmation()
    {
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var treasury = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var member = app.Browser();
        using var login = await LoginAsync(member, owner);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var path = $"/api/v1/associations/{admin.Tenant}/announcements";
        var notice = new PublishAnnouncement(Guid.NewGuid(), "Pool cleaning", "The pool will reopen at noon.", false, false);
        var urgent = new PublishAnnouncement(Guid.NewGuid(), "Water disruption", "Please check building updates.\r\nThe office will post more information.", true, false);
        Assert.Empty((await member.GetFromJsonAsync<AnnouncementPage>(path))!.Items);
        using var denied = await PostAsync(member, path, notice);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var regular = await PostAsync(manager, path, notice);
        Assert.Equal(HttpStatusCode.NoContent, regular.StatusCode);
        using var unconfirmed = await PostAsync(treasury, path, urgent);
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        urgent = urgent with { EmergencyConfirmed = true };
        using var published = await PostAsync(treasury, path, urgent);
        Assert.Equal(HttpStatusCode.NoContent, published.StatusCode);
        using var replay = await PostAsync(treasury, path, urgent);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        using var conflict = await PostAsync(treasury, path, urgent with { Body = "Different text" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        using var listing = await member.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
        Assert.True(listing.Headers.CacheControl?.NoStore);
        var feed = (await listing.Content.ReadFromJsonAsync<AnnouncementPage>())!;
        Assert.Equal(new[] { urgent.Id, notice.Id }, feed.Items.Select(item => item.Id));
        Assert.True(feed.Items[0].Emergency);
        Assert.Equal(urgent.Body!.ReplaceLineEndings("\n"), feed.Items[0].Body);
        Assert.False(feed.Items[1].Emergency);
        Assert.Empty((await member.GetFromJsonAsync<AnnouncementPage>(path + "?before=1"))!.Items);
        using var outside = await member.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/announcements");
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        using var anonymous = app.Browser();
        using var signedOut = await anonymous.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);

        var withdraw = path + $"/{urgent.Id}/withdraw";
        using var blockedWithdrawal = await PostAsync(member, withdraw, new { });
        Assert.Equal(HttpStatusCode.Forbidden, blockedWithdrawal.StatusCode);
        using var withdrawn = await PostAsync(manager, withdraw, new { });
        Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        using var repeatWithdrawal = await PostAsync(manager, withdraw, new { });
        Assert.Equal(HttpStatusCode.NoContent, repeatWithdrawal.StatusCode);
        Assert.Equal(notice.Id, Assert.Single((await member.GetFromJsonAsync<AnnouncementPage>(path))!.Items).Id);
        using var restoreByReplay = await PostAsync(treasury, path, urgent);
        Assert.Equal(HttpStatusCode.Conflict, restoreByReplay.StatusCode);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.Where(item => item.Payload.Contains("\"announcement\""))
            .OrderBy(item => item.Sequence).Select(item => item.Payload).ToListAsync();
        Assert.Collection(events, item => Assert.Contains("announcement.published", item),
            item => Assert.Contains("announcement.published", item), item => Assert.Contains("announcement.withdrawn", item));
        Assert.All(events, item =>
        {
            Assert.DoesNotContain(urgent.Title!, item);
            Assert.DoesNotContain(notice.Body!, item);
        });
    }

    [Fact]
    public async Task AnnouncementSmsUsesCommunityConsentAndPreservesEmergencyDelivery()
    {
        var transport = new CaptureSms();
        app.SmsTransport = transport;
        var admin = await AdministratorAsync();
        using var publisher = admin.Client;
        var optedIn = await CreateUserAsync();
        var optedOut = await CreateUserAsync();
        var unlinked = await CreateUserAsync();
        await GrantAsync(optedIn, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(optedOut, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(unlinked, AssociationRole.Resident, admin.Tenant);
        using var first = app.Browser();
        using var second = app.Browser();
        using var orphan = app.Browser();
        using var firstLogin = await LoginAsync(first, optedIn);
        using var secondLogin = await LoginAsync(second, optedOut);
        using var orphanLogin = await LoginAsync(orphan, unlinked);
        firstLogin.EnsureSuccessStatusCode();
        secondLogin.EnsureSuccessStatusCode();
        orphanLogin.EnsureSuccessStatusCode();

        var association = $"/api/v1/associations/{admin.Tenant}";
        var path = association + "/announcements";
        var profile = association + "/resident-profile";
        const string firstNumber = "+639170005010";
        const string secondNumber = "+639170005020";
        foreach (var (client, number) in new[] { (first, firstNumber), (second, secondNumber), (orphan, "+639170005030") })
        {
            using var verification = await PostAsync(client, profile + "/mobile/verify", new { number });
            verification.EnsureSuccessStatusCode();
            using var confirmation = await PostAsync(client, profile + "/mobile/confirm", new { code = transport.Code });
            confirmation.EnsureSuccessStatusCode();
        }
        async Task ConsentAsync(HttpClient client, bool enabled)
        {
            using var saved = await PostAsync(client, profile + "/consent", new { communityUpdates = enabled }, HttpMethod.Put);
            saved.EnsureSuccessStatusCode();
        }
        var regular = new PublishAnnouncement(Guid.NewGuid(), "Internal activity notice", "Private activity details", false, false);
        using var published = await PostAsync(publisher, path, regular);
        published.EnsureSuccessStatusCode();
        var regularSms = path + $"/{regular.Id}/sms";
        using var forbidden = await PostAsync(first, regularSms, new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(new AnnouncementSmsReceipt(0, 0, 0, 0, 0), await publisher.GetFromJsonAsync<AnnouncementSmsReceipt>(regularSms));
        await ConsentAsync(first, true);
        await ConsentAsync(orphan, true);
        transport.Available = false;
        Assert.Equal(new AnnouncementSmsReceipt(0, 0, 0, 0, 1, false), await publisher.GetFromJsonAsync<AnnouncementSmsReceipt>(regularSms));
        using var unavailable = await PostAsync(publisher, regularSms, new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        transport.Available = true;
        await ConsentAsync(first, false);
        using var noConsent = await PostAsync(publisher, regularSms, new { });
        Assert.Equal(new AnnouncementSmsReceipt(0, 0, 0, 0, 0), await noConsent.Content.ReadFromJsonAsync<AnnouncementSmsReceipt>());
        await ConsentAsync(first, true);
        transport.Submitted = false;
        var concurrent = await Task.WhenAll(PostAsync(publisher, regularSms, new { }), PostAsync(publisher, regularSms, new { }));
        foreach (var response in concurrent) { using (response) { response.EnsureSuccessStatusCode(); } }
        var optionalAlert = Assert.Single(transport.Alerts);
        Assert.Equal(firstNumber, optionalAlert.Number);
        Assert.Contains("New announcement", optionalAlert.Message);
        Assert.Equal(new AnnouncementSmsReceipt(0, 1, 0, 0, 0), await publisher.GetFromJsonAsync<AnnouncementSmsReceipt>(regularSms));

        var emergency = regular with { Id = Guid.NewGuid(), Emergency = true };
        using var unconfirmed = await PostAsync(publisher, path, emergency);
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        using var confirmed = await PostAsync(publisher, path, emergency with { EmergencyConfirmed = true });
        confirmed.EnsureSuccessStatusCode();
        Assert.Single(transport.Alerts);
        var emergencySms = path + $"/{emergency.Id}/sms";
        Assert.Equal(new AnnouncementSmsReceipt(0, 0, 0, 0, 2), await publisher.GetFromJsonAsync<AnnouncementSmsReceipt>(emergencySms));
        transport.Submitted = true;
        using var sent = await PostAsync(publisher, emergencySms, new { });
        Assert.Equal(new AnnouncementSmsReceipt(2, 0, 0, 0, 0), await sent.Content.ReadFromJsonAsync<AnnouncementSmsReceipt>());
        Assert.Equal(new[] { firstNumber, secondNumber }, transport.Alerts.Skip(1).Select(item => item.Number).Order().ToArray());
        Assert.All(transport.Alerts.Skip(1), alert => Assert.Contains("Emergency notice", alert.Message));
        Assert.All(transport.Alerts, alert =>
        {
            Assert.DoesNotContain(regular.Title!, alert.Message);
            Assert.DoesNotContain(regular.Body!, alert.Message);
        });

        using var withdrawn = await PostAsync(publisher, path + $"/{regular.Id}/withdraw", new { });
        withdrawn.EnsureSuccessStatusCode();
        using var blocked = await PostAsync(publisher, regularSms, new { });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.Where(row => row.Payload.Contains("announcement_sms.")).Select(row => row.Payload).ToListAsync();
        Assert.Equal(6, events.Count);
        Assert.All(events, payload =>
        {
            Assert.DoesNotContain(firstNumber, payload);
            Assert.DoesNotContain(secondNumber, payload);
            Assert.DoesNotContain(regular.Body!, payload);
        });
    }

    [Fact]
    public async Task AnnouncementEmailUsesVerifiedContactsAndDoesNotRepeatRelayAttempts()
    {
        var config = app.Services.GetRequiredService<IConfiguration>();
        config["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        config["InvitationEmail:Host"] = "unused.example.test";
        config["InvitationEmail:From"] = "announcements@example.test";
        var relay = (CaptureMail)app.MailTransport!;
        var admin = await AdministratorAsync();
        using var publisher = admin.Client;
        using var outsider = (await AdministratorAsync()).Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        await GrantAsync(await CreateUserAsync(), AssociationRole.Owner, admin.Tenant);
        var unlinkedResident = await CreateUserAsync();
        await GrantAsync(unlinkedResident, AssociationRole.Resident, admin.Tenant);
        using var member = app.Browser();
        using var memberLogin = await LoginAsync(member, owner);
        var path = $"/api/v1/associations/{admin.Tenant}/announcements";
        var notice = new PublishAnnouncement(Guid.NewGuid(), "Internal elevator update", "Private building directions", true, true);
        using var published = await PostAsync(publisher, path, notice);
        Assert.Equal(HttpStatusCode.NoContent, published.StatusCode);
        var email = path + $"/{notice.Id}/email";
        using var memberDenied = await PostAsync(member, email, new { });
        using var outsideDenied = await outsider.GetAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, memberDenied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, outsideDenied.StatusCode);
        Assert.Equal(new AnnouncementEmailReceipt(0, 0, 0, 2, 0), await publisher.GetFromJsonAsync<AnnouncementEmailReceipt>(email));

        var contact = path + "/email-contact";
        const string address = "announcement-owner@example.test";
        using var request = await PostAsync(member, contact + "/verify", new { email = address });
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        var code = relay.Body!.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
        using var confirmed = await PostAsync(member, contact + "/confirm", new { code });
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(new AnnouncementEmailReceipt(0, 0, 0, 1, 1), await publisher.GetFromJsonAsync<AnnouncementEmailReceipt>(email));
        Assert.Equal(1, relay.SentCount);

        using var sent = await PostAsync(publisher, email, new { });
        Assert.Equal(new AnnouncementEmailReceipt(1, 0, 0, 1, 0), await sent.Content.ReadFromJsonAsync<AnnouncementEmailReceipt>());
        Assert.Equal(address, relay.Address);
        Assert.Contains("Emergency notice", relay.Subject);
        Assert.Contains($"https://onboarding.example.test/onboarding/?association={admin.Tenant:D}", relay.Body);
        Assert.DoesNotContain(notice.Title!, relay.Body);
        Assert.DoesNotContain(notice.Body!, relay.Body);
        using var repeated = await PostAsync(publisher, email, new { });
        Assert.Equal(new AnnouncementEmailReceipt(1, 0, 0, 1, 0), await repeated.Content.ReadFromJsonAsync<AnnouncementEmailReceipt>());

        var regular = notice with { Id = Guid.NewGuid(), Emergency = false, EmergencyConfirmed = false };
        using var publishedRegular = await PostAsync(publisher, path, regular);
        Assert.Equal(HttpStatusCode.NoContent, publishedRegular.StatusCode);
        relay.Fail = true;
        var regularEmail = path + $"/{regular.Id}/email";
        using var uncertain = await PostAsync(publisher, regularEmail, new { });
        Assert.Equal(new AnnouncementEmailReceipt(0, 1, 0, 1, 0), await uncertain.Content.ReadFromJsonAsync<AnnouncementEmailReceipt>());
        Assert.Equal("New announcement in KomunidadPH", relay.Subject);
        using var uncertainRetry = await PostAsync(publisher, regularEmail, new { });
        Assert.Equal(new AnnouncementEmailReceipt(0, 1, 0, 1, 0), await uncertainRetry.Content.ReadFromJsonAsync<AnnouncementEmailReceipt>());
        Assert.Equal(3, relay.SentCount);
        using var withdrawn = await PostAsync(publisher, path + $"/{regular.Id}/withdraw", new { });
        Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        using var afterWithdrawal = await PostAsync(publisher, regularEmail, new { });
        Assert.Equal(HttpStatusCode.Conflict, afterWithdrawal.StatusCode);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.Where(x => x.Payload.Contains("announcement_email.")).Select(x => x.Payload).ToListAsync();
        Assert.Equal(4, events.Count);
        Assert.All(events, item =>
        {
            Assert.DoesNotContain(address, item);
            Assert.DoesNotContain(notice.Title!, item);
            Assert.DoesNotContain(notice.Body!, item);
        });
    }

    [Fact]
    public async Task ComplianceEmailsUseVerifiedOfficersAndDoNotRepeatAfterRelayUncertainty()
    {
        var config = app.Services.GetRequiredService<IConfiguration>();
        config["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        config["InvitationEmail:Host"] = "unused.example.test";
        config["InvitationEmail:From"] = "reminders@example.test";
        var transport = (CaptureMail)app.MailTransport!;
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        var treasury = await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant);
        using var treasurer = treasury.Client;
        var unverified = await CreateUserAsync();
        await GrantAsync(unverified, AssociationRole.Treasurer, admin.Tenant);
        var path = $"/api/v1/associations/{admin.Tenant}/compliance";
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var draft = new SaveComplianceDeadline(Guid.NewGuid(), "Synthetic restricted calendar text", "Internal",
            "Treasury", today.AddDays(2), 1, false, 0, "Treasurer");
        using var initial = await PostAsync(manager, path, draft, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        Assert.Equal("Treasurer", (await initial.Content.ReadFromJsonAsync<ComplianceItem>())!.ReminderRole);
        using var invalid = await PostAsync(manager, path, draft with { ReminderRole = "Owner" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        async Task VerifyAsync(HttpClient officer, string email)
        {
            using var challenge = await PostAsync(officer, path + "/email-contact/verify", new { email });
            Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
            var code = transport.Body!.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
            using var confirmation = await PostAsync(officer, path + "/email-contact/confirm", new { code });
            Assert.Equal(HttpStatusCode.NoContent, confirmation.StatusCode);
        }
        await VerifyAsync(manager, "other-role@example.test");
        await VerifyAsync(treasurer, "responsible@example.test");
        await using var scope = app.Services.CreateAsyncScope();
        var delivery = scope.ServiceProvider.GetRequiredService<ComplianceReminderDelivery>();
        Assert.Equal(0, await delivery.RunTenantAsync(admin.Tenant, default));
        using var insideWindow = await PostAsync(manager, path, draft with { DueOn = today, Revision = 1 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, insideWindow.StatusCode);
        using var overdue = await PostAsync(manager, path, draft with { Id = Guid.NewGuid(), DueOn = today.AddDays(-1) }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, overdue.StatusCode);
        using var inAppOnly = await PostAsync(manager, path, draft with { Id = Guid.NewGuid(), DueOn = today, ReminderRole = null }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, inAppOnly.StatusCode);

        var sendsBefore = transport.SentCount;
        var claimed = await Task.WhenAll(delivery.RunTenantAsync(admin.Tenant, default), delivery.RunTenantAsync(admin.Tenant, default));
        Assert.Equal(1, claimed.Sum());
        Assert.Equal(sendsBefore + 1, transport.SentCount);
        Assert.Equal("responsible@example.test", transport.Address);
        Assert.Contains($"/onboarding/?association={admin.Tenant:D}", transport.Body);
        Assert.DoesNotContain(draft.Title!, transport.Body);

        using var rescheduled = await PostAsync(manager, path, draft with { DueOn = today.AddDays(1), Revision = 2 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, rescheduled.StatusCode);
        transport.Fail = true;
        Assert.Equal(1, await delivery.RunTenantAsync(admin.Tenant, default));
        Assert.Equal(0, await delivery.RunTenantAsync(admin.Tenant, default));
        Assert.Equal(sendsBefore + 2, transport.SentCount);

        await using var db = database.CreateContext(admin.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var attempts = await db.ComplianceReminderAttempts.AsNoTracking().OrderBy(item => item.DueOn).ToListAsync();
        Assert.Equal(new bool?[] { true, false }, attempts.Select(item => item.Submitted));
        Assert.All(attempts, item => Assert.Equal(treasury.User.Id, item.RecipientId));
        var events = await db.AuditEvents.Where(item => item.Payload.Contains("compliance_reminder_attempt")).ToListAsync();
        Assert.Equal(4, events.Count);
        Assert.All(events, item => Assert.DoesNotContain("@example.test", item.Payload));
    }

    [Fact]
    public async Task TransparencyDocumentsRequireBoardPublicationAndHideWithdrawnFiles()
    {
        var association = await AdministratorAsync();
        using var manager = association.Client;
        var boardAccount = await AdministratorAsync(AssociationRole.BoardMember, association.Tenant);
        using var board = boardAccount.Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, association.Tenant);
        using var member = app.Browser();
        using var login = await LoginAsync(member, owner);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var path = $"/api/v1/associations/{association.Tenant}/transparency/documents";
        var upload = new PublishTransparencyDocument(Guid.NewGuid(), "Approved association budget", "Budget",
            "%PDF-1.4\n% synthetic member-facing budget\n%%EOF\n"u8.ToArray(), true);
        Assert.Empty((await member.GetFromJsonAsync<TransparencyDocumentPage>(path))!.Items);
        using var forbidden = await PostAsync(manager, path, upload);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var unconfirmed = await PostAsync(board, path, upload with { Confirmed = false });
        Assert.Equal(HttpStatusCode.BadRequest, unconfirmed.StatusCode);
        using var invalid = await PostAsync(board, path, upload with { Pdf = "%PDF-1.4\nmissing trailer"u8.ToArray() });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var published = await PostAsync(board, path, upload);
        Assert.Equal(HttpStatusCode.NoContent, published.StatusCode);
        using var retry = await PostAsync(board, path, upload);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using var conflict = await PostAsync(board, path, upload with { Title = "Different title" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        using var listing = await member.GetAsync(path);
        Assert.True(listing.Headers.CacheControl?.NoStore);
        using var listingJson = JsonDocument.Parse(await listing.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "category", "id", "publishedAt", "title" },
            listingJson.RootElement.GetProperty("items")[0].EnumerateObject().Select(x => x.Name).Order());
        var item = Assert.Single((await listing.Content.ReadFromJsonAsync<TransparencyDocumentPage>())!.Items);
        Assert.Equal(upload.Id, item.Id);
        Assert.Equal(upload.Title, item.Title);
        Assert.Empty((await member.GetFromJsonAsync<TransparencyDocumentPage>(path + "?before=1"))!.Items);
        var pdfPath = path + $"/{upload.Id}/pdf";
        using var downloaded = await member.GetAsync(pdfPath);
        Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
        Assert.Equal("attachment", downloaded.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("application/pdf", downloaded.Content.Headers.ContentType?.MediaType);
        Assert.True(downloaded.Headers.CacheControl?.NoStore);
        Assert.Equal(upload.Pdf, await downloaded.Content.ReadAsByteArrayAsync());
        using var outside = await member.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/transparency/documents/{upload.Id}/pdf");
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        using var anonymous = app.Browser();
        using var signedOut = await anonymous.GetAsync(pdfPath);
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);

        var withdraw = path + $"/{upload.Id}/withdraw";
        using var ownerWithdrawal = await PostAsync(member, withdraw, new { });
        Assert.Equal(HttpStatusCode.Forbidden, ownerWithdrawal.StatusCode);
        using var withdrawn = await PostAsync(board, withdraw, new { });
        Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        using var repeatWithdrawal = await PostAsync(board, withdraw, new { });
        Assert.Equal(HttpStatusCode.NoContent, repeatWithdrawal.StatusCode);
        using var removed = await member.GetAsync(pdfPath);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
        Assert.Empty((await member.GetFromJsonAsync<TransparencyDocumentPage>(path))!.Items);
        using var restoreByRetry = await PostAsync(board, path, upload);
        Assert.Equal(HttpStatusCode.Conflict, restoreByRetry.StatusCode);

        await using var db = database.CreateContext(association.Tenant);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.AsNoTracking().Where(x => x.Payload.Contains("transparency_document"))
            .OrderBy(x => x.Sequence).Select(x => x.Payload).ToListAsync();
        Assert.Collection(events, content => Assert.Contains("transparency_document.published", content),
            content => Assert.Contains("transparency_document.withdrawn", content));
        Assert.All(events, content => Assert.DoesNotContain(upload.Title!, content));
    }

    [Fact]
    public async Task ComplianceDeadlinesAreTenantScopedAuditedAndUsePhilippineDates()
    {
        var localDate = DateOnly.FromDateTime(app.Clock.Now.UtcDateTime).AddDays(1);
        app.Clock.Now = new DateTimeOffset(localDate.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var path = $"/api/v1/associations/{admin.Tenant}/compliance";
        var draft = new SaveComplianceDeadline(Guid.NewGuid(), "Confirm annual filing", "Regulatory",
            "Treasurer and Audit Committee", localDate.AddDays(2), 3, false, 0);
        var workspace = (await treasurer.GetFromJsonAsync<AssociationWorkspace>($"/api/v1/associations/{admin.Tenant}/workspace"))!;
        Assert.True(workspace.CanReadCompliance);
        Assert.False(workspace.CanManageCompliance);
        using var denied = await PostAsync(treasurer, path, draft, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var crossTenant = await manager.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/compliance");
        Assert.Equal(HttpStatusCode.Forbidden, crossTenant.StatusCode);
        using var invalid = await PostAsync(manager, path, draft with { ReminderDays = 91 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var created = await PostAsync(manager, path, draft, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var first = (await created.Content.ReadFromJsonAsync<ComplianceItem>())!;
        Assert.Equal(1, first.Revision);
        Assert.Equal("due_soon", first.Status);
        using var replay = await PostAsync(manager, path, draft, HttpMethod.Put);
        Assert.Equal(first, await replay.Content.ReadFromJsonAsync<ComplianceItem>());

        using var futureResponse = await PostAsync(manager, path,
            draft with { Id = Guid.NewGuid(), DueOn = localDate.AddDays(15) }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, futureResponse.StatusCode);
        var reminders = (await treasurer.GetFromJsonAsync<ComplianceCalendar>(path + "?remindersOnly=true"))!;
        Assert.Equal(localDate, reminders.AsOf);
        Assert.Equal(first, Assert.Single(reminders.Items));
        using var edited = await PostAsync(manager, path, draft with { DueOn = localDate, Revision = 1 }, HttpMethod.Put);
        var second = (await edited.Content.ReadFromJsonAsync<ComplianceItem>())!;
        Assert.Equal("due_today", second.Status);
        Assert.Equal(2, second.Revision);
        using var stale = await PostAsync(manager, path, draft with { Revision = 1, ReminderDays = 1 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var completion = await PostAsync(manager, path, draft with { DueOn = localDate, Revision = 2, Completed = true }, HttpMethod.Put);
        var completed = (await completion.Content.ReadFromJsonAsync<ComplianceItem>())!;
        Assert.Equal("completed", completed.Status);
        Assert.Equal(app.Clock.Now, completed.CompletedAt);
        Assert.Empty((await treasurer.GetFromJsonAsync<ComplianceCalendar>(path + "?remindersOnly=true"))!.Items);
        using var reopening = await PostAsync(manager, path, draft with { DueOn = localDate.AddDays(-1), Revision = 3 }, HttpMethod.Put);
        Assert.Equal("overdue", (await reopening.Content.ReadFromJsonAsync<ComplianceItem>())!.Status);
        var saved = (await treasurer.GetFromJsonAsync<ComplianceCalendar>(path))!;
        Assert.Equal(new[] { "overdue", "upcoming" }, saved.Items.Select(item => item.Status));

        await using var databaseContext = database.CreateContext(admin.Tenant);
        await using var transaction = await databaseContext.Database.BeginTransactionAsync();
        var events = await databaseContext.AuditEvents.AsNoTracking().Where(item => item.Payload.Contains("compliance_deadline"))
            .OrderBy(item => item.Sequence).Select(item => item.Payload).ToListAsync();
        Assert.Equal(5, events.Count);
        Assert.Contains(events, payload => payload.Contains("compliance_deadline.completed"));
        Assert.Contains(events, payload => payload.Contains("compliance_deadline.reopened"));
        Assert.All(events, payload => Assert.DoesNotContain(draft.Title!, payload));
    }

    [Fact]
    public async Task HoaRosterCertificationPreservesReferenceAndSignedEvidencePrivately()
    {
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        var root = $"/api/v1/associations/{admin.Tenant}";
        var units = root + "/units";
        var unit = await CreateUnitAsync(manager, units, "ROSTER-01");
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var unitPath = units + $"/{unit.Id}/occupancies";
        using var owner = await PostAsync(manager, unitPath, new CreateOccupancyRequest("Owner", today.AddDays(-1), null, "Reference Owner", "Individual", null));
        Assert.Equal(HttpStatusCode.Created, owner.StatusCode);
        var path = root + "/finance-reports/member-rosters";
        var request = new CaptureMemberRoster(Guid.NewGuid());
        using var unauthorized = await PostAsync(manager, path, request);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorized.StatusCode);
        using var saved = await PostAsync(board, path, request);
        using var repeatedCapture = await PostAsync(board, path, request);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeatedCapture.StatusCode);
        var initial = Assert.Single((await board.GetFromJsonAsync<CertifiedMemberRosterPage>(path))!.Items);
        Assert.Equal(request.Id, initial.Id);
        Assert.Equal(today, initial.AsOf);
        Assert.Equal(1, initial.RowCount);
        Assert.Null(initial.RecordedAt);

        var reference = path + $"/{request.Id}/reference.csv";
        var certified = path + $"/{request.Id}/certified.pdf";
        using var beforeSignature = await PostAsync(board, certified, new { });
        Assert.Equal(HttpStatusCode.NotFound, beforeSignature.StatusCode);
        using var csv = await PostAsync(board, reference, new { });
        Assert.True(csv.Headers.CacheControl?.NoStore);
        var snapshot = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(initial.ReferenceSha256, Convert.ToHexStringLower(SHA256.HashData(snapshot)));
        Assert.Contains("Reference Owner", Encoding.UTF8.GetString(snapshot));

        using var coOwner = await PostAsync(manager, unitPath, new CreateOccupancyRequest("CoOwner", today, null, "New Co-owner", "Individual", null));
        Assert.Equal(HttpStatusCode.Created, coOwner.StatusCode);
        using var liveDraft = await PostAsync(board, root + "/finance-reports/members.csv", new { });
        Assert.Contains("New Co-owner", await liveDraft.Content.ReadAsStringAsync());

        var pdf = "%PDF-1.4\n% synthetic signed master list\n%%EOF"u8.ToArray();
        async Task<HttpResponseMessage> RecordAsync(string secretary, byte[] file)
        {
            var csrf = await board.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(secretary), "secretary");
            form.Add(new StringContent("Synthetic President"), "president");
            form.Add(new ByteArrayContent(file), "roster", "signed-members.pdf");
            using var message = new HttpRequestMessage(HttpMethod.Post, path + $"/{request.Id}/certify") { Content = form };
            message.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await board.SendAsync(message);
        }
        using var invalid = await RecordAsync("Synthetic Secretary", "not a PDF"u8.ToArray());
        using var missingName = await RecordAsync(" ", pdf);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingName.StatusCode);
        using var recorded = await RecordAsync("Synthetic Secretary", pdf);
        using var retry = await RecordAsync("Synthetic Secretary", pdf);
        using var changed = await RecordAsync("Other Secretary", pdf);
        Assert.Equal(HttpStatusCode.NoContent, recorded.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var entry = Assert.Single((await board.GetFromJsonAsync<CertifiedMemberRosterPage>(path))!.Items);
        Assert.Equal("Synthetic Secretary", entry.Secretary);
        Assert.Equal("Synthetic President", entry.President);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(pdf)), entry.CertifiedSha256);

        using var otherAssociation = await PostAsync(board,
            $"/api/v1/associations/{Guid.NewGuid()}/finance-reports/member-rosters/{request.Id}/certified.pdf", new { });
        using var noBoard = await PostAsync(manager, certified, new { });
        Assert.Equal(HttpStatusCode.Forbidden, otherAssociation.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noBoard.StatusCode);
        using var signed = await PostAsync(board, certified, new { });
        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);
        Assert.Equal("attachment", signed.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(signed.Headers.CacheControl?.NoStore);
        Assert.Equal(pdf, await signed.Content.ReadAsByteArrayAsync());
        using var historical = await PostAsync(board, reference, new { });
        Assert.Equal(snapshot, await historical.Content.ReadAsByteArrayAsync());
        await using var db = database.CreateContext(admin.Tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.Where(x => x.Payload.Contains("certified_member_roster")).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.DoesNotContain(events, x => x.Payload.Contains("Synthetic Secretary") || x.Payload.Contains("Reference Owner"));
    }

    [Fact]
    public async Task PropertyStructureAndBillToFollowAssociationScopeAndOccupancyDates()
    {
        var localDate = DateOnly.FromDateTime(app.Clock.Now.UtcDateTime);
        app.Clock.Now = new DateTimeOffset(localDate.ToDateTime(new TimeOnly(23, 30)), TimeSpan.FromHours(8)).ToUniversalTime();
        var admin = await AdministratorAsync();
        using var officer = admin.Client;
        var outside = await AdministratorAsync();
        using var otherOfficer = outside.Client;
        var path = $"/api/v1/associations/{admin.Tenant}/units";
        var unit = await CreateUnitAsync(officer, path, "BUILDING-LOT");
        var otherUnit = await CreateUnitAsync(officer, path, "OTHER-LOT");
        var unitPath = $"{path}/{unit.Id}";
        var start = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime).AddDays(-2);
        var expiry = localDate.AddDays(1);
        var phase = await NodeAsync("Phase", "P1", null);
        var block = await NodeAsync("Block", "B4", phase.Id);
        using var put = await PostAsync(officer, unitPath + "/property", new SetUnitPropertyRequest(block.Id, 65.25m), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        using var invalidParent = await PostAsync(officer, path + "/property-nodes",
            new CreatePropertyNodeRequest("Phase", "P2", block.Id));
        Assert.Equal(HttpStatusCode.BadRequest, invalidParent.StatusCode);
        using var outsideProfile = await otherOfficer.GetAsync(unitPath + "/property");
        Assert.Equal(HttpStatusCode.Forbidden, outsideProfile.StatusCode);

        var owner = await OccupancyAsync("Synthetic Corporate Owner", "Corporate", "Owner", null);
        var tenant = await OccupancyAsync("Synthetic Tenant", "Individual", "Tenant", expiry);
        using var overlappingOwner = await PostAsync(officer, unitPath + "/occupancies",
            new CreateOccupancyRequest("Owner", start, null, "Another Owner", "Individual", null));
        Assert.Equal(HttpStatusCode.Conflict, overlappingOwner.StatusCode);
        var details = (await officer.GetFromJsonAsync<UnitPropertyItem>(unitPath + "/property"))!;
        Assert.Equal(block.Id, details.PropertyNodeId);
        Assert.Equal(65.25m, details.AreaSqm);
        Assert.Equal(owner.Id, details.BillTo!.Id);

        using var wrongUnit = await PostAsync(officer, $"{path}/{otherUnit.Id}/bill-to", new SetUnitBillToRequest(tenant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, wrongUnit.StatusCode);
        using var designate = await PostAsync(officer, unitPath + "/bill-to", new SetUnitBillToRequest(tenant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, designate.StatusCode);
        Assert.Equal(tenant.Id, (await officer.GetFromJsonAsync<UnitPropertyItem>(unitPath + "/property"))!.BillTo!.Id);

        using var repeatedPerson = await PostAsync(officer, unitPath + "/occupancies",
            new CreateOccupancyRequest("CoOwner", start, null, null, null, owner.PersonId));
        Assert.Equal(HttpStatusCode.Created, repeatedPerson.StatusCode);
        await OccupancyAsync("Áida, \"Dela Cruz\"", "Individual", "CoOwner", null);
        await OccupancyAsync("Synthetic Former Co-owner", "Individual", "CoOwner", expiry);
        await OccupancyAsync("Synthetic Household", "Individual", "Household", null);
        using var formulaName = await PostAsync(officer, path + $"/{otherUnit.Id}/occupancies",
            new CreateOccupancyRequest("CoOwner", start, null, "=1+1", "Individual", null));
        Assert.Equal(HttpStatusCode.Created, formulaName.StatusCode);
        using var futureOwner = await PostAsync(officer, unitPath + "/occupancies",
            new CreateOccupancyRequest("CoOwner", expiry.AddDays(1), null, "Synthetic Future Co-owner", "Individual", null));
        Assert.Equal(HttpStatusCode.Created, futureOwner.StatusCode);

        var rosterPath = $"/api/v1/associations/{admin.Tenant}/finance-reports/members.csv";
        using var unrelatedReport = await PostAsync(officer, rosterPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, unrelatedReport.StatusCode);
        app.Clock.Now = new DateTimeOffset(expiry.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        Assert.Equal(owner.Id, (await officer.GetFromJsonAsync<UnitPropertyItem>(unitPath + "/property"))!.BillTo!.Id);

        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        using var outsideRoster = await PostAsync(board, $"/api/v1/associations/{outside.Tenant}/finance-reports/members.csv", new { });
        Assert.Equal(HttpStatusCode.Forbidden, outsideRoster.StatusCode);
        using var csv = await PostAsync(board, rosterPath, new { });
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.True(csv.Headers.CacheControl?.NoStore);
        Assert.Contains($"dhsud-member-list-draft-{expiry:yyyy-MM-dd}.csv", csv.Content.Headers.ContentDisposition!.ToString());
        var csvBytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.True(csvBytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        var lines = Encoding.UTF8.GetString(csvBytes).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.Equal("As of,Name,Ownership,Phase,Block,Lot / unit code", lines[0]);
        var coOwnerLine = $"{expiry:yyyy-MM-dd},\"Áida, \"\"Dela Cruz\"\"\",Co-owner,\"P1\",\"B4\",\"BUILDING-LOT\"";
        var ownerLine = $"{expiry:yyyy-MM-dd},\"Synthetic Corporate Owner\",Owner,\"P1\",\"B4\",\"BUILDING-LOT\"";
        Assert.InRange(Array.IndexOf(lines, coOwnerLine), 1, Array.IndexOf(lines, ownerLine) - 1);
        Assert.Contains($"{expiry:yyyy-MM-dd},\"'=1+1\",Co-owner,\"\",\"\",\"OTHER-LOT\"", lines);

        var member = await CreateUserAsync();
        await GrantAsync(member, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, member);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using var privateProfile = await resident.GetAsync(unitPath + "/property");
        Assert.Equal(HttpStatusCode.Forbidden, privateProfile.StatusCode);
        using var privateRoster = await PostAsync(resident, rosterPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, privateRoster.StatusCode);
        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var audit = await context.AuditEvents.Where(x => x.Payload.Contains("occupancy.recorded")).ToListAsync();
        Assert.Equal(8, audit.Count);
        Assert.All(audit, row => Assert.DoesNotContain("Synthetic", row.Payload));
        var rosterAudit = await context.AuditEvents.SingleAsync(x => x.Payload.Contains("member_roster_csv"));
        using var auditPayload = JsonDocument.Parse(rosterAudit.Payload);
        Assert.Equal(3, auditPayload.RootElement.GetProperty("after").GetProperty("rowCount").GetInt32());
        Assert.DoesNotContain("Synthetic", rosterAudit.Payload);
        Assert.DoesNotContain("Dela Cruz", rosterAudit.Payload);

        async Task<PropertyNodeItem> NodeAsync(string kind, string code, Guid? parent)
        {
            using var response = await PostAsync(officer, path + "/property-nodes", new CreatePropertyNodeRequest(kind, code, parent));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<PropertyNodeItem>())!;
        }

        async Task<UnitOccupancyItem> OccupancyAsync(string name, string kind, string relation, DateOnly? end)
        {
            using var response = await PostAsync(officer, unitPath + "/occupancies",
                new CreateOccupancyRequest(relation, start, end, name, kind, null));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<UnitOccupancyItem>())!;
        }
    }

    [Fact]
    public async Task OpeningWorkbookStagesAtomicallyAndOnlyTheTreasurerPostsAUnit()
    {
        var manager = await AdministratorAsync();
        using var administrator = manager.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, manager.Tenant)).Client;
        using var outsider = (await AdministratorAsync(AssociationRole.Treasurer)).Client;
        var path = $"/api/v1/associations/{manager.Tenant}";
        var first = await CreateUnitAsync(administrator, path + "/units", "A-1");
        var second = await CreateUnitAsync(administrator, path + "/units", "A-2");
        var queue = path + "/opening-balances";
        var date = DateOnly.FromDateTime(app.Clock.Now.UtcDateTime).AddDays(-1);

        using var invalidUpload = await ImportAsync(Workbook(("A-1", "12.34"), ("OTHER", "2"), ("A-2", "1.001")));
        var invalid = (await invalidUpload.Content.ReadFromJsonAsync<OpeningBalanceImportResult>())!;
        Assert.Null(invalid.ImportId);
        Assert.Equal(new[] { "import.unknown_unit", "import.invalid_amount" }, invalid.Issues.Select(x => x.Code));
        Assert.Empty((await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(queue))!.Items);
        using var duplicateUpload = await ImportAsync(Workbook(("A-1", "12.34"), ("a-1", "1")));
        Assert.Equal("import.duplicate_unit", Assert.Single((await duplicateUpload.Content.ReadFromJsonAsync<OpeningBalanceImportResult>())!.Issues).Code);

        using var valid = await ImportAsync(Workbook(("A-1", "12.34"), ("A-2", "-1.02")));
        var batch = (await valid.Content.ReadFromJsonAsync<OpeningBalanceImportResult>())!;
        Assert.NotNull(batch.ImportId);
        Assert.Equal(1132, batch.TotalCentavos);
        var items = (await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(queue))!.Items;
        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Equal("pending", item.Status));
        Assert.Empty(await EntriesAsync());

        var signFirst = queue + $"/{items.Single(x => x.UnitId == first.Id).Id}/sign-off";
        using var denied = await PostAsync(administrator, signFirst, new OpeningBalanceDecision(true, null));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var crossTenant = await PostAsync(outsider, signFirst, new OpeningBalanceDecision(true, null));
        Assert.Equal(HttpStatusCode.Forbidden, crossTenant.StatusCode);
        using var approve = await PostAsync(treasurer, signFirst, new OpeningBalanceDecision(true, null));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal("posted", (await approve.Content.ReadFromJsonAsync<OpeningBalanceItem>())!.Status);
        using var replay = await PostAsync(treasurer, signFirst, new OpeningBalanceDecision(true, null));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(1234, Assert.Single(await EntriesAsync()).AmountCentavos);

        using var flagged = await PostAsync(treasurer, queue + $"/{items.Single(x => x.UnitId == second.Id).Id}/sign-off",
            new OpeningBalanceDecision(false, "Reconcile the migration statement"));
        Assert.Equal("flagged", (await flagged.Content.ReadFromJsonAsync<OpeningBalanceItem>())!.Status);
        Assert.Single(await EntriesAsync());
        using var retry = await ImportAsync(Workbook(("A-2", "-1.00")));
        Assert.Equal(1, (await retry.Content.ReadFromJsonAsync<OpeningBalanceImportResult>())!.RowCount);
        using var postedUnit = await ImportAsync(Workbook(("A-1", "100")));
        Assert.Equal("import.unit_already_staged", Assert.Single((await postedUnit.Content.ReadFromJsonAsync<OpeningBalanceImportResult>())!.Issues).Code);

        async Task<HttpResponseMessage> ImportAsync(byte[] workbook)
        {
            var csrf = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var request = new HttpRequestMessage(HttpMethod.Post, path + $"/imports?asOf={date:yyyy-MM-dd}")
            {
                Content = new ByteArrayContent(workbook)
            };
            request.Content.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await administrator.SendAsync(request);
        }

        async Task<List<UnitOpeningEntry>> EntriesAsync()
        {
            await using var context = database.CreateContext(manager.Tenant);
            await using var transaction = await context.Database.BeginTransactionAsync();
            return await context.UnitOpeningEntries.ToListAsync();
        }
    }

    [Fact]
    public async Task PropertyWorkbookReviewsAtomicallyAndReplaysTheSameReceipt()
    {
        var association = await AdministratorAsync();
        using var manager = association.Client;
        using var outsider = (await AdministratorAsync()).Client;
        var path = $"/api/v1/associations/{association.Tenant}/units";
        var existing = await CreateUnitAsync(manager, path, "EXISTING");
        using var location = await PostAsync(manager, path + "/property-nodes", new CreatePropertyNodeRequest("Block", "B4", null));
        Assert.Equal(HttpStatusCode.Created, location.StatusCode);
        var block = (await location.Content.ReadFromJsonAsync<PropertyNodeItem>())!;

        var valid = PropertyWorkbook("NEW-1");
        using var denied = await UploadAsync(outsider, valid);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var invalid = await UploadAsync(manager, PropertyWorkbook("UNKNOWN"));
        var validation = (await invalid.Content.ReadFromJsonAsync<PropertyImportResult>())!;
        Assert.Equal(new ImportIssue(2, "import.unknown_unit", "Occupants"), Assert.Single(validation.Issues));
        using var previewResponse = await UploadAsync(manager, valid);
        var preview = (await previewResponse.Content.ReadFromJsonAsync<PropertyImportResult>())!;
        Assert.Null(preview.ImportId);
        Assert.Empty(preview.Issues);
        Assert.Equal(1, preview.UnitCount);
        Assert.Equal(2, preview.OccupancyCount);
        var unitsBefore = await manager.GetFromJsonAsync<AdministrationPage<UnitItem>>(path);
        Assert.Equal("EXISTING", Assert.Single(unitsBefore!.Items).Code);

        using var changed = await UploadAsync(manager, PropertyWorkbook("UNKNOWN"), preview.ReviewHash);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using var committed = await UploadAsync(manager, valid, preview.ReviewHash);
        var receipt = (await committed.Content.ReadFromJsonAsync<PropertyImportResult>())!;
        Assert.NotNull(receipt.ImportId);
        using var repeated = await UploadAsync(manager, valid, preview.ReviewHash);
        Assert.Equal(receipt.ImportId, (await repeated.Content.ReadFromJsonAsync<PropertyImportResult>())!.ImportId);
        var units = (await manager.GetFromJsonAsync<AdministrationPage<UnitItem>>(path))!.Items;
        var created = Assert.Single(units, unit => unit.Code == "NEW-1");
        var property = (await manager.GetFromJsonAsync<UnitPropertyItem>($"{path}/{created.Id}/property"))!;
        Assert.Equal(65.25m, property.AreaSqm);
        Assert.Equal(block.Id, property.PropertyNodeId);
        var owner = Assert.Single(property.Occupancies.Items);
        Assert.Equal("Corporate", owner.Kind);
        var existingProperty = (await manager.GetFromJsonAsync<UnitPropertyItem>($"{path}/{existing.Id}/property"))!;
        Assert.Equal(owner.PersonId, Assert.Single(existingProperty.Occupancies.Items).PersonId);

        await using var context = database.CreateContext(association.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var audit = await context.AuditEvents.SingleAsync(x => x.Payload.Contains("property_import.committed"));
        Assert.Contains(preview.ReviewHash, audit.Payload);
        Assert.DoesNotContain("Synthetic Import Owner", audit.Payload);

        static byte[] PropertyWorkbook(string occupantUnit) => WorkbookSheets(
            ("Units", ["Unit code", "Area (m²)", "Location path"], [["NEW-1", "65.25", "Block B4"]]),
            ("Occupants", ["Unit code", "Name", "Person type", "Relationship", "Start date", "End date", "Person reference"],
                [[occupantUnit, "Synthetic Import Owner", "Corporate", "Owner", "2020-01-01", "", "person-01"],
                 ["EXISTING", "Synthetic Import Owner", "Corporate", "CoOwner", "2020-01-01", "", "person-01"]]));

        async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] workbook, string? hash = null)
        {
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var request = new HttpRequestMessage(HttpMethod.Post, path + "/imports" +
                (hash is null ? "" : "?reviewHash=" + hash)) { Content = new ByteArrayContent(workbook) };
            request.Content.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await client.SendAsync(request);
        }
    }

    private static byte[] Workbook(params (string Code, string Amount)[] rows) => WorkbookSheets(
        ("Opening balances", ["Unit code", "Opening balance (PHP)"], rows.Select(x => new[] { x.Code, x.Amount }).ToArray()));

    private static byte[] WorkbookSheets(params (string Name, string[] Headers, string[][] Rows)[] sheets)
    {
        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            var names = string.Concat(sheets.Select((sheet, i) => $"""<sheet name="{sheet.Name}" sheetId="{i + 1}" r:id="rId{i + 1}"/>"""));
            Write("xl/workbook.xml", $"""
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                  xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                    <sheets>{names}</sheets>
                </workbook>
                """);
            var links = string.Concat(sheets.Select((_, i) =>
                $"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i + 1}.xml"/>"""));
            Write("xl/_rels/workbook.xml.rels", $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                    {links}
                </Relationships>
                """);
            for (var i = 0; i < sheets.Length; i++)
            {
                var data = string.Concat(sheets[i].Rows.Prepend(sheets[i].Headers).Select((row, index) =>
                {
                    var cells = string.Concat(row.Select((value, col) =>
                        $"""<c r="{(char)('A' + col)}{index + 1}" t="inlineStr"><is><t>{System.Security.SecurityElement.Escape(value)}</t></is></c>"""));
                    return $"""<row r="{index + 1}">{cells}</row>""";
                }));
                Write($"xl/worksheets/sheet{i + 1}.xml", $"""
                    <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>{data}</sheetData></worksheet>
                    """);
            }

            void Write(string path, string xml)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(xml);
            }
        }
        return bytes.ToArray();
    }

    [Fact]
    public async Task BillableSpacesAndRateInputsStayWithTheUnitAndAreAudited()
    {
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var outsider = (await AdministratorAsync()).Client;
        var units = $"/api/v1/associations/{admin.Tenant}/units";
        var unit = await CreateUnitAsync(manager, units, "UNIT-A");
        var otherUnit = await CreateUnitAsync(manager, units, "UNIT-B");
        var path = $"{units}/{unit.Id}";
        var billing = path + "/billing-inputs";
        using var area = await PostAsync(manager, path + "/property", new SetUnitPropertyRequest(null, 72.25m), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, area.StatusCode);
        using var invalid = await PostAsync(manager, billing, new SetUnitRateInputsRequest("residential", 1.12345m), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var saved = await PostAsync(manager, billing, new SetUnitRateInputsRequest(" residential ", 1.2500m), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        var create = new CreateBillableSpaceRequest("p-01", "Parking", 12.50m, "covered");
        using var created = await PostAsync(manager, path + "/spaces", create);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var parking = (await created.Content.ReadFromJsonAsync<BillableSpaceItem>())!;
        Assert.Equal("P-01", parking.Code);
        Assert.True(parking.Active);
        using var duplicate = await PostAsync(manager, path + "/spaces", create);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var deactivation = new UpdateBillableSpaceRequest("Parking", parking.AreaSqm, parking.RateClass, false);
        using var wrongUnit = await PostAsync(manager, $"{units}/{otherUnit.Id}/spaces/{parking.Id}", deactivation, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NotFound, wrongUnit.StatusCode);
        using var denied = await outsider.GetAsync(billing);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var inputs = (await manager.GetFromJsonAsync<UnitRateInputsItem>(billing))!;
        Assert.Equal("RESIDENTIAL", inputs.DuesClass);
        Assert.Equal(72.25m, inputs.AreaSqm);
        Assert.Equal(1.25m, inputs.ShareWeight);
        Assert.Equal("COVERED", Assert.Single(inputs.Spaces.Items).RateClass);
        using var deactivate = await PostAsync(manager, path + $"/spaces/{parking.Id}", deactivation, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.False((await deactivate.Content.ReadFromJsonAsync<BillableSpaceItem>())!.Active);
        Assert.False(Assert.Single((await manager.GetFromJsonAsync<UnitRateInputsItem>(billing))!.Spaces.Items).Active);

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Single(await context.AuditEvents.Where(x => x.Payload.Contains("unit.rate_inputs_updated")).ToListAsync());
        Assert.Single(await context.AuditEvents.Where(x => x.Payload.Contains("unit.property_updated")).ToListAsync());
        var spaceAudit = await context.AuditEvents.Where(x => x.Payload.Contains("billable_space.")).ToListAsync();
        Assert.Equal(2, spaceAudit.Count);
        Assert.All(spaceAudit, entry => Assert.DoesNotContain("P-01", entry.Payload));
    }

    [Fact]
    public async Task BillingPreviewUsesOnlyApprovedEffectiveRulesAndRollsSpacesIntoTheUnit()
    {
        var admin = await AdministratorAsync();
        using var proposer = admin.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        using var outsider = (await AdministratorAsync(AssociationRole.BoardMember)).Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var billing = association + "/billing";
        var first = await CreateUnitAsync(proposer, association + "/units", "A-1");
        var second = await CreateUnitAsync(proposer, association + "/units", "A-2");
        using var weights = await PostAsync(proposer, association + $"/units/{first.Id}/billing-inputs",
            new SetUnitRateInputsRequest(null, 1.005m), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, weights.StatusCode);
        using var classes = await PostAsync(proposer, association + $"/units/{second.Id}/billing-inputs",
            new SetUnitRateInputsRequest("AREA", null), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, classes.StatusCode);
        using var parking = await PostAsync(proposer, association + $"/units/{first.Id}/spaces",
            new CreateBillableSpaceRequest("P1", "Parking", 12.25m, null));
        Assert.Equal(HttpStatusCode.Created, parking.StatusCode);
        using var storage = await PostAsync(proposer, association + $"/units/{first.Id}/spaces",
            new CreateBillableSpaceRequest("S1", "Storage", null, "LOCKER"));
        Assert.Equal(HttpStatusCode.Created, storage.StatusCode);
        var today = (await board.GetFromJsonAsync<BillingRatePage>(billing + "/rates"))!.Today;
        var unitRate = await ProposeAsync("Unit", "PerShare", null, 100, today);
        var areaRate = await ProposeAsync("Unit", "PerSqm", "AREA", 200, today);
        var parkingRate = await ProposeAsync("Parking", "PerSqm", null, 101, today);
        var storageRate = await ProposeAsync("Storage", "PerClass", "LOCKER", 500, today);
        var nextRate = await ProposeAsync("Unit", "Flat", null, 200, today.AddDays(1));
        var pendingPreview = await PreviewAsync(today);
        Assert.All(pendingPreview.Units.Items.SelectMany(x => x.Lines), line => Assert.Equal("billing.missing_rate", line.Issue));
        using var self = await ApproveAsync(proposer, unitRate.Id);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        using var absentPdf = await PostAsync(board, billing + $"/rates/{unitRate.Id}/approve", new { });
        Assert.Equal(HttpStatusCode.BadRequest, absentPdf.StatusCode);
        using var crossTenant = await ApproveAsync(outsider, unitRate.Id);
        Assert.Equal(HttpStatusCode.Forbidden, crossTenant.StatusCode);
        foreach (var rate in new[] { unitRate, areaRate, parkingRate, storageRate, nextRate })
        {
            using var decision = await ApproveAsync(board, rate.Id);
            Assert.Equal(HttpStatusCode.OK, decision.StatusCode);
            Assert.NotNull((await decision.Content.ReadFromJsonAsync<BillingRateItem>())!.ResolutionSha256);
        }
        var current = await PreviewAsync(today);
        var priced = current.Units.Items.Single(x => x.UnitId == first.Id);
        Assert.Equal(new long?[] { 101, 1237, 500 }, priced.Lines.Select(x => x.AmountCentavos));
        Assert.Equal(1838, priced.TotalCentavos);
        var incomplete = current.Units.Items.Single(x => x.UnitId == second.Id);
        Assert.Equal("billing.missing_area", Assert.Single(incomplete.Lines).Issue);
        Assert.Null(incomplete.TotalCentavos);
        var tomorrow = await PreviewAsync(today.AddDays(1));
        Assert.Equal(1937, tomorrow.Units.Items.Single(x => x.UnitId == first.Id).TotalCentavos);
        using var pdf = await board.GetAsync(billing + $"/rates/{unitRate.Id}/resolution");
        Assert.Equal("attachment", pdf.Content.Headers.ContentDisposition?.DispositionType);

        async Task<BillingRateItem> ProposeAsync(string target, string basis, string? rateClass, long cents, DateOnly date)
        {
            using var response = await PostAsync(proposer, billing + "/rates", new ProposeBillingRateRequest(target, basis, rateClass, cents, date));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<BillingRateItem>())!;
        }

        async Task<DuesPreview> PreviewAsync(DateOnly date)
            => (await board.GetFromJsonAsync<DuesPreview>(billing + $"/preview?asOf={date:yyyy-MM-dd}"))!;

        async Task<HttpResponseMessage> ApproveAsync(HttpClient client, Guid id)
        {
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var request = new HttpRequestMessage(HttpMethod.Post, billing + $"/rates/{id}/approve")
            {
                Content = new ByteArrayContent("%PDF-1.4\n% resolution\n%%EOF\n"u8.ToArray())
            };
            request.Content.Headers.ContentType = new("application/pdf");
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await client.SendAsync(request);
        }
    }

    [Fact]
    public async Task ScheduledBillingRequiresApprovalAndPostsOnceAfterPhilippineDueDateStarts()
    {
        var admin = await AdministratorAsync(endsAt: app.Clock.Now.AddMonths(6));
        using var manager = admin.Client;
        var boardAccount = await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant, app.Clock.Now.AddMonths(6));
        using var board = boardAccount.Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var settings = association + "/settings";
        var billing = association + "/billing";
        var delinquency = association + "/finance-reports/delinquency";
        var goodStanding = association + "/finance-reports/good-standing";
        using (var denied = await manager.GetAsync(delinquency))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await manager.GetAsync(goodStanding))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var today = (await board.GetFromJsonAsync<BillingRatePage>(billing + "/rates"))!.Today;
        var dueOn = new DateOnly(today.Year, today.Month, 5).AddMonths(1);
        var localMidnight = new DateTimeOffset(dueOn.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        var clock = new MutableClock { Now = localMidnight };

        async Task<ScheduledBillingOutcome> RunAsync()
        {
            await using var context = database.CreateContext(admin.Tenant);
            var service = new BillingRateAdministration(context, new AdministrationActor(), clock, new SettingsResolver(context));
            return await service.PostScheduledRunAsync(CancellationToken.None);
        }

        Assert.Equal(ScheduledBillingOutcome.Skipped, await RunAsync());
        using var proposed = await PostAsync(manager, settings + "/" + SettingCatalog.ScheduledBillingDay,
            new { value = dueOn.Day, reason = "board_decision" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);
        var proposal = (await proposed.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        Assert.Equal("pending", proposal.Status);
        Assert.Equal(ScheduledBillingOutcome.Skipped, await RunAsync());
        using var approved = await PostAsync(board, settings + $"/versions/{proposal.Id}/decision", new { approved = true });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        using var penaltyProposal = await PostAsync(manager, settings + "/" + SettingCatalog.MonthlyPenaltyPercent,
            new { value = 5, reason = "board_decision" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, penaltyProposal.StatusCode);
        var penaltyVersion = (await penaltyProposal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        using var approvedPenalty = await PostAsync(board, settings + $"/versions/{penaltyVersion.Id}/decision", new { approved = true });
        Assert.Equal(HttpStatusCode.OK, approvedPenalty.StatusCode);
        clock.Now = localMidnight.AddSeconds(-1);
        Assert.Equal(ScheduledBillingOutcome.Skipped, await RunAsync());
        clock.Now = localMidnight;
        var unit = await CreateUnitAsync(manager, association + "/units", "SCHEDULED-1");
        Assert.Equal(ScheduledBillingOutcome.Blocked, await RunAsync());

        using var rateProposal = await PostAsync(manager, billing + "/rates",
            new ProposeBillingRateRequest("Unit", "Flat", null, 1234, dueOn));
        Assert.Equal(HttpStatusCode.Created, rateProposal.StatusCode);
        var rate = (await rateProposal.Content.ReadFromJsonAsync<BillingRateItem>())!;
        var csrf = await board.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        using var rateRequest = new HttpRequestMessage(HttpMethod.Post, billing + $"/rates/{rate.Id}/approve")
        {
            Content = new ByteArrayContent("%PDF-1.4\n% scheduled rate resolution\n%%EOF\n"u8.ToArray())
        };
        rateRequest.Content.Headers.ContentType = new("application/pdf");
        rateRequest.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        using var approvedRate = await board.SendAsync(rateRequest);
        Assert.Equal(HttpStatusCode.OK, approvedRate.StatusCode);

        clock.Now = localMidnight.AddHours(3);
        var outcomes = await Task.WhenAll(RunAsync(), RunAsync());
        Assert.Contains(ScheduledBillingOutcome.Posted, outcomes);
        Assert.Contains(ScheduledBillingOutcome.AlreadyPosted, outcomes);
        var review = (await board.GetFromJsonAsync<BillingRunReview>(billing + $"/runs/review?dueOn={dueOn:yyyy-MM-dd}"))!;
        Assert.True(review.PostedRun!.Scheduled);
        Assert.Equal(1234, review.PostedRun.TotalCentavos);
        Assert.Equal(dueOn, review.PostedRun.DueOn);
        await using (var stored = database.CreateContext(admin.Tenant))
        await using (var transaction = await stored.Database.BeginTransactionAsync())
        {
            Assert.Null((await stored.BillingRuns.SingleAsync()).PostedBy);
            Assert.Equal(rate.Id, (await stored.DuesChargeEntries.SingleAsync()).RateId);
            var audit = await stored.AuditEvents.SingleAsync(x => x.Payload.Contains("billing_run.posted"));
            using var payload = JsonDocument.Parse(audit.Payload);
            Assert.Equal("scheduled", payload.RootElement.GetProperty("after").GetProperty("source").GetString());
            Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("actorId").ValueKind);
        }

        async Task<FinanceDashboard> ReadDashboardAsync()
        {
            await using var dashboardDb = database.CreateContext(admin.Tenant);
            return await new UnitAccessAdministration(dashboardDb, new AdministrationActor(admin.User.Id, true),
                clock, new SettingsResolver(dashboardDb)).ReadFinanceDashboardAsync(CancellationToken.None);
        }
        async Task<DelinquencyReport> ReadDelinquencyAsync()
        {
            await using var reportDb = database.CreateContext(admin.Tenant);
            return await new UnitAccessAdministration(reportDb, new AdministrationActor(boardAccount.User.Id, true),
                clock, new SettingsResolver(reportDb)).ReadDelinquencyAsync(default);
        }
        async Task<GoodStandingReport> ReadGoodStandingAsync()
        {
            await using var reportDb = database.CreateContext(admin.Tenant);
            return await new UnitAccessAdministration(reportDb, new AdministrationActor(boardAccount.User.Id, true),
                clock, new SettingsResolver(reportDb)).ReadGoodStandingAsync(default);
        }
        var firstMonth = await ReadDashboardAsync();
        Assert.Equal(1234, firstMonth.ReceivableCentavos);
        Assert.Equal(1, firstMonth.AssessedUnits);
        Assert.Equal(0, firstMonth.DelinquentUnits);
        Assert.Equal(12, firstMonth.Collections.Count);
        Assert.Empty((await ReadDelinquencyAsync()).Units);
        Assert.Equal("SCHEDULED-1", Assert.Single((await ReadGoodStandingAsync()).UnitCodes));
        clock.Now = clock.Now.AddMonths(1);
        Assert.Equal(ScheduledBillingOutcome.Posted, await RunAsync());
        var secondMonth = await ReadDashboardAsync();
        Assert.Equal(2468, secondMonth.ReceivableCentavos);
        Assert.Equal(0, secondMonth.DelinquentUnits);
        clock.Now = clock.Now.AddDays(1);
        Assert.Equal(1, (await ReadDashboardAsync()).DelinquentUnits);

        app.Clock.Now = clock.Now;
        using (var boardReader = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client)
        {
            using var response = await boardReader.GetAsync(delinquency);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var report = (await response.Content.ReadFromJsonAsync<DelinquencyReport>())!;
            Assert.Equal(secondMonth.AsOf.AddDays(1), report.AsOf);
            Assert.Equal(2468, report.TotalOverdueDuesCentavos);
            Assert.Equal(new DelinquencyItem("SCHEDULED-1", 2, 2468, 2468), Assert.Single(report.Units));

            using var standingResponse = await boardReader.GetAsync(goodStanding);
            Assert.Equal(HttpStatusCode.OK, standingResponse.StatusCode);
            Assert.True(standingResponse.Headers.CacheControl?.NoStore);
            var standing = (await standingResponse.Content.ReadFromJsonAsync<GoodStandingReport>())!;
            Assert.Equal(report.AsOf, standing.AsOf);
            Assert.Equal(1, standing.TotalUnits);
            Assert.Empty(standing.UnitCodes);
        }
        var treasurer = await CreateUserAsync();
        await GrantAsync(treasurer, AssociationRole.Treasurer, admin.Tenant, clock.Now.AddMonths(4));
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant, clock.Now.AddMonths(4));
        var options = new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.AppConnectionString).Options;
        UnitAccessAdministration Service(KomunidadDbContext context, Guid actorId)
            => new(context, new AdministrationActor(actorId, true), clock, new SettingsResolver(context));
        KomunidadDbContext ActingContext(Guid actorId)
            => new(options, new TenantScope(admin.Tenant), new AuditContext(actorId));
        var auditReader = await CreateUserAsync();
        await GrantAsync(auditReader, AssociationRole.AuditCommittee, admin.Tenant);
        await using (var auditDb = ActingContext(auditReader.Id))
        {
            await Assert.ThrowsAsync<AdministrationException>(() => Service(auditDb, auditReader.Id).ReadDelinquencyAsync(default));
            await Assert.ThrowsAsync<AdministrationException>(() => Service(auditDb, auditReader.Id).ReadGoodStandingAsync(default));
        }
        await using (var managementDb = ActingContext(admin.User.Id))
            await Service(managementDb, admin.User.Id).GrantAsync(unit.Id, new CreateUnitGrantRequest(owner.Id, "Owner", null), default);
        await using var treasuryDb = ActingContext(treasurer.Id);
        var treasury = Service(treasuryDb, treasurer.Id);
        var terms = await treasury.ReadPaymentPlanTermsAsync(unit.Id, default);
        var offer = new OfferPaymentPlanRequest(Guid.NewGuid(), 3, terms.TotalCentavos, terms.FirstDueOn, terms.OwnerGrantId);
        Assert.Equal("Awaiting owner acceptance", (await treasury.OfferPaymentPlanAsync(unit.Id, offer, default)).Status);
        Assert.Equal(1, (await ReadDashboardAsync()).DelinquentUnits);
        await using var ownerDb = ActingContext(owner.Id);
        var ownerAccess = Service(ownerDb, owner.Id);
        Assert.Equal(124, (await ownerAccess.ReadPenaltyPreviewAsync(unit.Id, default)).TotalEstimatedCentavos);
        await ownerAccess.AcceptPaymentPlanAsync(unit.Id, offer.Id, default);
        var protectedEstimate = await ownerAccess.ReadPenaltyPreviewAsync(unit.Id, default);
        Assert.Equal(0, protectedEstimate.TotalEstimatedCentavos);
        Assert.Equal(2468, protectedEstimate.Charges.Sum(x => x.PlanProtectedCentavos));
        var currentPlan = await ReadDashboardAsync();
        Assert.Equal(0, currentPlan.DelinquentUnits);
        Assert.Empty((await ReadDelinquencyAsync()).Units);
        Assert.Equal("SCHEDULED-1", Assert.Single((await ReadGoodStandingAsync()).UnitCodes));
        Assert.Equal(2468, currentPlan.ReceivableCentavos);
        Assert.Equal(0, currentPlan.FullyPaidUnits);
        clock.Now = new DateTimeOffset(terms.FirstDueOn.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        Assert.Equal(1, (await ReadDashboardAsync()).DelinquentUnits);
        Assert.Equal(2, Assert.Single((await ReadDelinquencyAsync()).Units).OverduePeriods);
        Assert.Empty((await ReadGoodStandingAsync()).UnitCodes);
        Assert.Equal(124, (await ownerAccess.ReadPenaltyPreviewAsync(unit.Id, default)).TotalEstimatedCentavos);
        await treasury.PostOfficePaymentAsync(unit.Id, new PostOfficePaymentRequest(Guid.NewGuid(), 1646, "Cash", null), default);
        Assert.Equal(0, (await ReadDashboardAsync()).DelinquentUnits);
        clock.Now = localMidnight.AddMonths(2).AddHours(3);
        Assert.Equal(ScheduledBillingOutcome.Posted, await RunAsync());
        clock.Now = clock.Now.AddMonths(1);
        Assert.Equal(ScheduledBillingOutcome.Posted, await RunAsync());
        clock.Now = clock.Now.AddDays(1);
        Assert.Equal("Current", (await ownerAccess.ReadOwnerPaymentPlanAsync(unit.Id, default))!.Status);
        Assert.Equal(1, (await ReadDashboardAsync()).DelinquentUnits);
        var laterDelinquency = Assert.Single((await ReadDelinquencyAsync()).Units);
        Assert.Equal(2468, laterDelinquency.OverdueDuesCentavos);
        Assert.Equal(3290, laterDelinquency.OutstandingCentavos);
        Assert.Empty((await ReadGoodStandingAsync()).UnitCodes);
        Assert.Equal(124, (await ownerAccess.ReadPenaltyPreviewAsync(unit.Id, default)).TotalEstimatedCentavos);

        await using (var managementDb = ActingContext(admin.User.Id))
        {
            var management = Service(managementDb, admin.User.Id);
            await management.CreateAsync(new CreateUnitRequest("UNASSESSED-B"), default);
            await management.CreateAsync(new CreateUnitRequest("UNASSESSED-A"), default);
        }
        var withUnassessed = await ReadGoodStandingAsync();
        Assert.Equal(3, withUnassessed.TotalUnits);
        Assert.Equal(new[] { "UNASSESSED-A", "UNASSESSED-B" }, withUnassessed.UnitCodes);
    }

    [Fact]
    public async Task MonthlyRunPostsOnceAndStatementsFollowOwnerGrants()
    {
        var sms = new CaptureSms();
        app.SmsTransport = sms;
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        var treasuryAccount = await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant, app.Clock.Now.AddMonths(3));
        using var treasurer = treasuryAccount.Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var billing = association + "/billing";
        var unit = await CreateUnitAsync(manager, association + "/units", "MONTHLY-1");
        var unitPath = association + $"/units/{unit.Id}/property";
        var today = (await board.GetFromJsonAsync<BillingRatePage>(billing + "/rates"))!.Today;
        var dueOn = today.AddDays(1);
        var openingQueue = association + "/opening-balances";
        using var import = await UploadWorkbookAsync(manager, association + $"/imports?asOf={today:yyyy-MM-dd}", Workbook(("MONTHLY-1", "-2.50")));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var opening = Assert.Single((await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(openingQueue))!.Items);
        using var unsigned = await manager.GetAsync(association + $"/units/{unit.Id}/statement?asOf={today:yyyy-MM-dd}");
        Assert.Null((await unsigned.Content.ReadFromJsonAsync<UnitStatement>())!.Opening);
        using var signed = await PostAsync(treasurer, openingQueue + $"/{opening.Id}/sign-off", new OpeningBalanceDecision(true, null));
        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);
        using var proposed = await PostAsync(manager, billing + "/rates",
            new ProposeBillingRateRequest("Unit", "PerSqm", null, 100, today));
        Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);
        var rate = (await proposed.Content.ReadFromJsonAsync<BillingRateItem>())!;
        var csrf = await board.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        using var approvalRequest = new HttpRequestMessage(HttpMethod.Post, billing + $"/rates/{rate.Id}/approve")
        {
            Content = new ByteArrayContent("%PDF-1.4\n% resolution\n%%EOF\n"u8.ToArray())
        };
        approvalRequest.Content.Headers.ContentType = new("application/pdf");
        approvalRequest.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        using var approved = await board.SendAsync(approvalRequest);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        using var storage = await PostAsync(manager, association + $"/units/{unit.Id}/spaces",
            new CreateBillableSpaceRequest("STORE-1", "Storage", null, null));
        Assert.Equal(HttpStatusCode.Created, storage.StatusCode);
        using var storageProposal = await PostAsync(manager, billing + "/rates",
            new ProposeBillingRateRequest("Storage", "Flat", null, 200, today));
        var storageRate = (await storageProposal.Content.ReadFromJsonAsync<BillingRateItem>())!;
        using var storageApproval = new HttpRequestMessage(HttpMethod.Post, billing + $"/rates/{storageRate.Id}/approve")
        {
            Content = new ByteArrayContent("%PDF-1.4\n% storage resolution\n%%EOF\n"u8.ToArray())
        };
        storageApproval.Content.Headers.ContentType = new("application/pdf");
        storageApproval.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        using var approvedStorage = await board.SendAsync(storageApproval);
        Assert.Equal(HttpStatusCode.OK, approvedStorage.StatusCode);
        var reviewPath = billing + $"/runs/review?dueOn={dueOn:yyyy-MM-dd}";
        var blocked = (await treasurer.GetFromJsonAsync<BillingRunReview>(reviewPath))!;
        Assert.Null(blocked.ReviewHash);
        Assert.Equal(1, blocked.BlockedUnitCount);
        Assert.Equal("billing.missing_area", Assert.Single(Assert.Single(blocked.Units).Lines, item => item.SpaceId is null).Issue);
        using var setArea = await PostAsync(manager, unitPath, new SetUnitPropertyRequest(null, 10m), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, setArea.StatusCode);
        var firstReview = (await treasurer.GetFromJsonAsync<BillingRunReview>(reviewPath))!;
        Assert.NotNull(firstReview.ReviewHash);
        var reviewRequest = new PostBillingRunRequest(dueOn, firstReview.ReviewHash);
        using var denied = await PostAsync(manager, billing + "/runs", reviewRequest);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var changed = await PostAsync(manager, association + "/settings/billing.grace_days",
            new { value = 4, reason = "routine_update" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, changed.StatusCode);
        using var stale = await PostAsync(treasurer, billing + "/runs", reviewRequest);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("billing.run_review_changed", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var fresh = (await treasurer.GetFromJsonAsync<BillingRunReview>(reviewPath))!;
        Assert.NotEqual(firstReview.ReviewHash, fresh.ReviewHash);
        var confirmed = new PostBillingRunRequest(dueOn, fresh.ReviewHash!);
        using var posted = await PostAsync(treasurer, billing + "/runs", confirmed);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var receipt = (await posted.Content.ReadFromJsonAsync<BillingRunItem>())!;
        Assert.Equal(1200, receipt.TotalCentavos);
        using var replay = await PostAsync(treasurer, billing + "/runs", confirmed);
        Assert.Equal(receipt.Id, (await replay.Content.ReadFromJsonAsync<BillingRunItem>())!.Id);
        var sameMonth = new DateOnly(dueOn.Year, dueOn.Month, dueOn.Day == 1 ? 2 : 1);
        using var duplicate = await PostAsync(treasurer, billing + "/runs", confirmed with { DueOn = sameMonth });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var postedReview = (await board.GetFromJsonAsync<BillingRunReview>(reviewPath))!;
        Assert.Equal(receipt.Id, postedReview.PostedRun!.Id);
        Assert.Null(postedReview.ReviewHash);

        var second = await CreateUnitAsync(manager, association + "/units", "MONTHLY-2");
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant, app.Clock.Now.AddMonths(3));
        await GrantAsync(owner, AssociationRole.Resident, admin.Tenant);
        using var ownerBrowser = app.Browser();
        using var login = await LoginAsync(ownerBrowser, owner);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var unitUrl = association + $"/units/{unit.Id}";
        using var ownerGrantResponse = await PostAsync(manager, unitUrl + "/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        Assert.Equal(HttpStatusCode.Created, ownerGrantResponse.StatusCode);
        var ownerGrant = (await ownerGrantResponse.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        using var residentGrant = await PostAsync(manager, association + $"/units/{second.Id}/grants",
            new CreateUnitGrantRequest(owner.Id, "Resident", app.Clock.Now.AddDays(1)));
        Assert.Equal(HttpStatusCode.Created, residentGrant.StatusCode);
        var workspace = await ownerBrowser.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace");
        Assert.True(workspace!.CanReadUnitStatements);
        Assert.False(workspace.CanManageUnits || workspace.CanReadBillingRates);
        var available = await ownerBrowser.GetFromJsonAsync<AdministrationPage<UnitItem>>(association + "/units/statements");
        Assert.Equal(unit.Id, Assert.Single(available!.Items).Id);
        var residentHome = unitUrl + "/resident-home";
        using var privateHome = await ownerBrowser.GetAsync(residentHome);
        Assert.True(privateHome.Headers.CacheControl?.NoStore);
        var homeBalance = (await privateHome.Content.ReadFromJsonAsync<ResidentHomeBalance>())!;
        Assert.True(homeBalance.CanSubmitBankDeposit);
        using var unavailableHome = await ownerBrowser.GetAsync(association + $"/units/{second.Id}/resident-home");
        Assert.Equal(HttpStatusCode.NotFound, unavailableHome.StatusCode);
        var deliverPath = billing + $"/runs/{receipt.Id}/deliver-statements";
        var smsPath = billing + $"/runs/{receipt.Id}/sms-statements";
        var mobilePath = association + "/resident-profile/mobile";
        var smsConsent = mobilePath + "/statement-sms";
        const string mobile = "+639170005726";
        using var needsMobile = await PostAsync(ownerBrowser, smsConsent, new { enabled = true }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, needsMobile.StatusCode);
        using var phoneRequested = await PostAsync(ownerBrowser, mobilePath + "/verify", new { number = mobile });
        phoneRequested.EnsureSuccessStatusCode();
        using var phoneConfirmed = await PostAsync(ownerBrowser, mobilePath + "/confirm", new { code = sms.Code });
        phoneConfirmed.EnsureSuccessStatusCode();
        var residentContact = (await ownerBrowser.GetFromJsonAsync<ResidentProfile>(association + "/resident-profile"))!.AssociationMobile!;
        Assert.False(residentContact.StatementSmsEnabled);
        using var optedIn = await PostAsync(ownerBrowser, smsConsent, new { enabled = true }, HttpMethod.Put);
        optedIn.EnsureSuccessStatusCode();
        using var beforeDeliverySms = await PostAsync(treasurer, smsPath, new { });
        Assert.Equal(new StatementSmsReceipt(0, 0, 0, 0, 0), await beforeDeliverySms.Content.ReadFromJsonAsync<StatementSmsReceipt>());
        var inboxPath = association + "/units/statement-deliveries";
        using var deliveryDenied = await PostAsync(manager, deliverPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, deliveryDenied.StatusCode);
        Assert.Empty((await ownerBrowser.GetFromJsonAsync<ReceivedStatement[]>(inboxPath))!);
        using var delivered = await PostAsync(treasurer, deliverPath, new { });
        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        Assert.Equal(new StatementDeliveryReceipt(1, 0, 0), await delivered.Content.ReadFromJsonAsync<StatementDeliveryReceipt>());
        using var repeatDelivery = await PostAsync(treasurer, deliverPath, new { });
        Assert.Equal(new StatementDeliveryReceipt(0, 1, 0), await repeatDelivery.Content.ReadFromJsonAsync<StatementDeliveryReceipt>());
        var received = Assert.Single((await ownerBrowser.GetFromJsonAsync<ReceivedStatement[]>(inboxPath))!);
        Assert.Equal(unit.Id, received.UnitId);
        Assert.Equal(dueOn, received.DueOn);
        using var smsDenied = await PostAsync(manager, smsPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, smsDenied.StatusCode);
        using var optedOut = await PostAsync(ownerBrowser, smsConsent, new { enabled = false }, HttpMethod.Put);
        optedOut.EnsureSuccessStatusCode();
        using var noConsent = await PostAsync(treasurer, smsPath, new { });
        Assert.Equal(new StatementSmsReceipt(0, 0, 0, 0, 0), await noConsent.Content.ReadFromJsonAsync<StatementSmsReceipt>());
        using var reenabled = await PostAsync(ownerBrowser, smsConsent, new { enabled = true }, HttpMethod.Put);
        reenabled.EnsureSuccessStatusCode();
        sms.Submitted = false;
        var smsResponses = await Task.WhenAll(PostAsync(treasurer, smsPath, new { }), PostAsync(treasurer, smsPath, new { }));
        var smsReceipts = new List<StatementSmsReceipt>();
        foreach (var response in smsResponses)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
                smsReceipts.Add((await response.Content.ReadFromJsonAsync<StatementSmsReceipt>())!);
            }
        }
        Assert.Contains(new StatementSmsReceipt(0, 1, 0, 0, 0), smsReceipts);
        Assert.Contains(new StatementSmsReceipt(0, 0, 0, 1, 0), smsReceipts);
        var alert = Assert.Single(sms.Alerts);
        Assert.Equal(mobile, alert.Number);
        Assert.Contains("Delivered statements", alert.Message);
        Assert.DoesNotContain(unit.Code, alert.Message);
        Assert.DoesNotContain(dueOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), alert.Message);
        var emailPath = billing + $"/runs/{receipt.Id}/email-statements";
        var config = app.Services.GetRequiredService<IConfiguration>();
        config["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        config["InvitationEmail:Host"] = "unused.example.test";
        config["InvitationEmail:From"] = "billing@example.test";
        using var emailDenied = await PostAsync(manager, emailPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, emailDenied.StatusCode);
        using var awaitingEmail = await PostAsync(treasurer, emailPath, new { });
        Assert.Equal(new StatementEmailReceipt(0, 0, 0, 1, 0),
            await awaitingEmail.Content.ReadFromJsonAsync<StatementEmailReceipt>());
        var contact = association + "/units/billing-contact";
        using var requestedCode = await PostAsync(ownerBrowser, contact + "/verify", new { email = "statement-owner@example.test" });
        Assert.Equal(HttpStatusCode.OK, requestedCode.StatusCode);
        var relay = (CaptureMail)app.MailTransport!;
        var emailCode = relay.Body!.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
        using var verifiedContact = await PostAsync(ownerBrowser, contact + "/confirm", new { code = emailCode });
        Assert.Equal(HttpStatusCode.NoContent, verifiedContact.StatusCode);
        using var emailed = await PostAsync(treasurer, emailPath, new { });
        Assert.Equal(new StatementEmailReceipt(1, 0, 0, 0, 0), await emailed.Content.ReadFromJsonAsync<StatementEmailReceipt>());
        Assert.Equal("statement-owner@example.test", relay.Address);
        Assert.Contains($"https://onboarding.example.test/onboarding/?association={admin.Tenant:D}", relay.Body);
        Assert.DoesNotContain(unit.Code, relay.Body);
        Assert.DoesNotContain(dueOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), relay.Body);
        using var emailRetry = await PostAsync(treasurer, emailPath, new { });
        Assert.Equal(new StatementEmailReceipt(0, 0, 1, 0, 0), await emailRetry.Content.ReadFromJsonAsync<StatementEmailReceipt>());
        Assert.Equal(2, relay.SentCount);
        using var unowned = await ownerBrowser.GetAsync(association + $"/units/{second.Id}/statement");
        Assert.Equal(HttpStatusCode.NotFound, unowned.StatusCode);
        using var boardStatement = await board.GetAsync(unitUrl + "/statement");
        Assert.Equal(HttpStatusCode.Forbidden, boardStatement.StatusCode);
        var earlier = await treasurer.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={today:yyyy-MM-dd}");
        Assert.Equal(-250, earlier!.BalanceCentavos);
        Assert.Empty(earlier.Charges.Items);
        var firstPage = await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}&limit=1");
        Assert.Equal(-250, firstPage!.Opening!.AmountCentavos);
        Assert.Equal(1200, firstPage.DuesCentavos);
        Assert.Equal(950, firstPage.BalanceCentavos);
        Assert.Equal(750, Assert.Single(firstPage.Charges.Items).BalanceCentavos);
        var through = Uri.EscapeDataString(firstPage.Through.ToString("O", CultureInfo.InvariantCulture));
        var nextPage = await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl +
            $"/statement?asOf={dueOn:yyyy-MM-dd}&limit=1&after={firstPage.Charges.NextCursor}&through={through}");
        var space = Assert.Single(nextPage!.Charges.Items);
        Assert.Equal("STORE-1", space.SpaceCode);
        Assert.Equal(950, space.BalanceCentavos);
        Assert.Null(nextPage.Charges.NextCursor);
        Assert.False(space.CanReverse);
        Assert.True(space.CanDispute);
        var treasurerStatement = (await treasurer.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}"))!;
        Assert.True(Assert.Single(treasurerStatement.Charges.Items, item => item.Id == space.Id).CanReverse);
        var disputesPath = association + "/units/charge-disputes";
        var fileDispute = new FileChargeDisputeRequest("Please check the storage\nrate used.");
        var spaceDisputePath = unitUrl + $"/statement/charges/{space.Id}/dispute";
        var estimatePath = unitUrl + "/penalty-preview";
        Assert.Equal(0, (await ownerBrowser.GetFromJsonAsync<PenaltyPreview>(estimatePath))!.MonthlyPercent);
        var penaltyRunPath = billing + "/penalties";
        Assert.Equal(0, (await treasurer.GetFromJsonAsync<PenaltyRunReview>(penaltyRunPath + "/review"))!.MonthlyPercent);
        using var forbiddenReview = await board.GetAsync(penaltyRunPath + "/review");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenReview.StatusCode);
        using var proposedPenalty = await PostAsync(manager, association + "/settings/" + SettingCatalog.MonthlyPenaltyPercent,
            new { value = 5, reason = "board_decision" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposedPenalty.StatusCode);
        var penalty = (await proposedPenalty.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        Assert.Equal("pending", penalty.Status);
        Assert.Equal(0, (await ownerBrowser.GetFromJsonAsync<PenaltyPreview>(estimatePath))!.MonthlyPercent);
        using var approvedPenalty = await PostAsync(board, association + $"/settings/versions/{penalty.Id}/decision", new { approved = true });
        Assert.Equal(HttpStatusCode.OK, approvedPenalty.StatusCode);
        using var unavailableEstimate = await ownerBrowser.GetAsync(association + $"/units/{second.Id}/penalty-preview");
        Assert.Equal(HttpStatusCode.NotFound, unavailableEstimate.StatusCode);
        var estimateClock = new MutableClock
        {
            Now = new DateTimeOffset(dueOn.AddDays(4).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime()
        };
        async Task<PenaltyPreview> ReadEstimateAsync()
        {
            await using var estimateDb = database.CreateContext(admin.Tenant);
            return await new UnitAccessAdministration(estimateDb, new AdministrationActor(owner.Id, false),
                estimateClock, new SettingsResolver(estimateDb)).ReadPenaltyPreviewAsync(unit.Id, default);
        }
        Assert.Equal(0, (await ReadEstimateAsync()).TotalEstimatedCentavos);
        estimateClock.Now = estimateClock.Now.AddDays(1);
        Assert.Equal(48, (await ReadEstimateAsync()).TotalEstimatedCentavos);
        var penaltyOptions = new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.AppConnectionString).Options;
        UnitAccessAdministration PenaltyService(KomunidadDbContext context, Guid userId, bool mfa)
            => new(context, new AdministrationActor(userId, mfa), estimateClock, new SettingsResolver(context));
        await using var treasuryDb = new KomunidadDbContext(penaltyOptions, new TenantScope(admin.Tenant), new AuditContext(treasuryAccount.User.Id));
        var penaltyOffice = PenaltyService(treasuryDb, treasuryAccount.User.Id, true);
        var firstPenaltyReview = await penaltyOffice.ReviewPenaltyRunAsync(default);
        Assert.Equal(48, firstPenaltyReview.TotalCentavos);
        using var disputeNotAllowed = await PostAsync(manager, spaceDisputePath, fileDispute);
        Assert.Equal(HttpStatusCode.Forbidden, disputeNotAllowed.StatusCode);
        using var filed = await PostAsync(ownerBrowser, spaceDisputePath, fileDispute);
        Assert.Equal(HttpStatusCode.NoContent, filed.StatusCode);
        using var repeatedDispute = await PostAsync(ownerBrowser, spaceDisputePath, fileDispute);
        Assert.Equal(HttpStatusCode.NoContent, repeatedDispute.StatusCode);
        var openStatement = await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}");
        Assert.Equal("Open", Assert.Single(openStatement!.Charges.Items, item => item.Id == space.Id).DisputeStatus);
        var openHome = (await ownerBrowser.GetFromJsonAsync<ResidentHomeBalance>(residentHome))!;
        Assert.Equal(homeBalance.BalanceCentavos, openHome.BalanceCentavos);
        var currentStatement = (await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + "/statement"))!;
        Assert.Equal(currentStatement.AsOf, openHome.AsOf);
        Assert.Equal(currentStatement.BalanceCentavos, openHome.BalanceCentavos);
        Assert.Equal(1, openHome.OpenDisputes);
        var pausedEstimate = await ReadEstimateAsync();
        Assert.Equal(38, pausedEstimate.TotalEstimatedCentavos);
        Assert.True(Assert.Single(pausedEstimate.Charges, item => item.ChargeId == space.Id).DisputePaused);
        using var queueDenied = await ownerBrowser.GetAsync(disputesPath);
        Assert.Equal(HttpStatusCode.Forbidden, queueDenied.StatusCode);
        var queue = await board.GetFromJsonAsync<AdministrationPage<ChargeDisputeItem>>(disputesPath + "?openOnly=true");
        var openDispute = Assert.Single(queue!.Items);
        Assert.Equal(space.Id, openDispute.ChargeId);
        Assert.Equal(fileDispute.Reason, openDispute.Reason);
        Assert.True(openDispute.CanDecide);
        var reversalPath = unitUrl + $"/statement/charges/{space.Id}/reverse";
        var request = new ReverseDuesChargeRequest("Duplicate storage charge");
        using var held = await PostAsync(treasurer, reversalPath, request);
        Assert.Equal(HttpStatusCode.Conflict, held.StatusCode);
        using var upheld = await PostAsync(board, disputesPath + $"/{space.Id}/decision",
            new DecideChargeDisputeRequest(false, "The published storage rate applies."));
        Assert.Equal(HttpStatusCode.NoContent, upheld.StatusCode);
        Assert.Empty((await board.GetFromJsonAsync<AdministrationPage<ChargeDisputeItem>>(disputesPath + "?openOnly=true"))!.Items);
        Assert.Equal(0, (await ownerBrowser.GetFromJsonAsync<ResidentHomeBalance>(residentHome))!.OpenDisputes);
        var upheldStatement = await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}");
        Assert.Equal("Upheld", Assert.Single(upheldStatement!.Charges.Items, item => item.Id == space.Id).DisputeStatus);
        Assert.Equal(48, (await ReadEstimateAsync()).TotalEstimatedCentavos);
        using var ownerDenied = await PostAsync(ownerBrowser, reversalPath, request);
        Assert.Equal(HttpStatusCode.Forbidden, ownerDenied.StatusCode);
        using var managementDenied = await PostAsync(manager, reversalPath, request);
        Assert.Equal(HttpStatusCode.Forbidden, managementDenied.StatusCode);
        using var reasonRequired = await PostAsync(treasurer, reversalPath, new ReverseDuesChargeRequest(" "));
        Assert.Equal(HttpStatusCode.BadRequest, reasonRequired.StatusCode);
        using var wrongUnit = await PostAsync(treasurer,
            association + $"/units/{second.Id}/statement/charges/{space.Id}/reverse", request);
        Assert.Equal(HttpStatusCode.NotFound, wrongUnit.StatusCode);
        using var reversed = await PostAsync(treasurer, reversalPath, request);
        Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
        var reversal = (await reversed.Content.ReadFromJsonAsync<DuesReversalItem>())!;
        Assert.Equal(-200, reversal.AmountCentavos);
        Assert.Equal(dueOn, reversal.EffectiveOn);
        Assert.Equal(request.Reason, reversal.Reason);
        using var repeatedReversal = await PostAsync(treasurer, reversalPath, request);
        Assert.Equal(reversal.Id, (await repeatedReversal.Content.ReadFromJsonAsync<DuesReversalItem>())!.Id);
        using var conflictingReversal = await PostAsync(treasurer, reversalPath, new ReverseDuesChargeRequest("A different correction"));
        Assert.Equal(HttpStatusCode.Conflict, conflictingReversal.StatusCode);
        var corrected = (await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}"))!;
        Assert.Equal(1200, corrected.DuesCentavos);
        Assert.Equal(-200, corrected.ReversalCentavos);
        Assert.Equal(750, corrected.BalanceCentavos);
        Assert.Contains(corrected.Charges.Items, item => item.Id == space.Id && item.AmountCentavos == 200 && item.OriginalChargeId == null);
        var credit = Assert.Single(corrected.Charges.Items, item => item.OriginalChargeId == space.Id);
        Assert.Equal(750, credit.BalanceCentavos);
        Assert.Equal(dueOn, credit.EntryOn);
        var beforeReversalDate = (await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={today:yyyy-MM-dd}"))!;
        Assert.Equal(-250, beforeReversalDate.BalanceCentavos);
        Assert.Equal(0, beforeReversalDate.ReversalCentavos);
        var payment = new PostOfficePaymentRequest(Guid.NewGuid(), 300, "Cash", "000125");
        using var ownerPaymentDenied = await PostAsync(ownerBrowser, unitUrl + "/payments", payment);
        Assert.Equal(HttpStatusCode.Forbidden, ownerPaymentDenied.StatusCode);
        using var paymentPosted = await PostAsync(treasurer, unitUrl + "/payments", payment);
        Assert.Equal(HttpStatusCode.OK, paymentPosted.StatusCode);
        var paid = (await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}"))!;
        Assert.Equal(-300, paid.PaymentCentavos);
        Assert.Equal(450, paid.BalanceCentavos);
        Assert.Equal(23, (await ReadEstimateAsync()).TotalEstimatedCentavos);
        var initialPost = new PostPenaltyRunRequest(firstPenaltyReview.AssessedOn, firstPenaltyReview.ReviewHash!);
        var stalePenalty = await Assert.ThrowsAsync<AdministrationException>(() => penaltyOffice.PostPenaltyRunAsync(initialPost, default));
        Assert.Equal("penalty.review_changed", stalePenalty.Code);
        var updatedPenaltyReview = await penaltyOffice.ReviewPenaltyRunAsync(default);
        var assessed = Assert.Single(updatedPenaltyReview.Lines);
        Assert.Equal(450, assessed.PrincipalCentavos);
        Assert.Equal(23, assessed.AmountCentavos);
        var postPenalty = new PostPenaltyRunRequest(updatedPenaltyReview.AssessedOn, updatedPenaltyReview.ReviewHash!);
        using var forbiddenPost = await PostAsync(ownerBrowser, penaltyRunPath, postPenalty);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPost.StatusCode);
        var penaltyReceipt = await penaltyOffice.PostPenaltyRunAsync(postPenalty, default);
        Assert.Equal(penaltyReceipt, await penaltyOffice.PostPenaltyRunAsync(postPenalty, default));
        var alreadyPosted = await Assert.ThrowsAsync<AdministrationException>(() =>
            penaltyOffice.PostPenaltyRunAsync(postPenalty with { ReviewHash = new string('a', 64) }, default));
        Assert.Equal("penalty.run_exists", alreadyPosted.Code);
        var postedPenaltyReview = await penaltyOffice.ReviewPenaltyRunAsync(default);
        Assert.Equal(penaltyReceipt, postedPenaltyReview.PostedRun);
        Assert.Equal(4, postedPenaltyReview.GraceDays);
        await using var penaltyOwnerDb = new KomunidadDbContext(penaltyOptions, new TenantScope(admin.Tenant), new AuditContext(owner.Id));
        var penaltyOwner = PenaltyService(penaltyOwnerDb, owner.Id, false);
        var postedStatement = await penaltyOwner.ReadStatementAsync(unit.Id, null, 0, 50, null, default);
        Assert.Equal(473, postedStatement.BalanceCentavos);
        Assert.Equal(23, postedStatement.PenaltyCentavos);
        var penaltyLine = Assert.Single(postedStatement.Charges.Items, row => row.IsPenalty);
        Assert.Equal(dueOn, penaltyLine.DueOn);
        Assert.Equal(postPenalty.AssessedOn, penaltyLine.EntryOn);
        Assert.Equal(473, penaltyLine.BalanceCentavos);
        Assert.True((await ReadEstimateAsync()).PeriodPosted);
        Assert.Equal(473, (await penaltyOffice.ReadFinanceDashboardAsync(default)).ReceivableCentavos);
        Assert.True(penaltyLine.CanDispute);
        var penaltyDispute = new FileChargeDisputeRequest("Please review this late penalty.");
        await penaltyOwner.FileChargeDisputeAsync(unit.Id, penaltyLine.Id, penaltyDispute, default);
        await penaltyOwner.FileChargeDisputeAsync(unit.Id, penaltyLine.Id, penaltyDispute, default);
        var disputedPenalty = Assert.Single((await penaltyOffice.ListChargeDisputesAsync(null, 50, true, default)).Items);
        Assert.True(disputedPenalty.IsPenalty);
        Assert.Equal(23, disputedPenalty.AmountCentavos);
        var correction = new ReverseDuesChargeRequest("Correct an assessed penalty");
        var blockedCorrection = await Assert.ThrowsAsync<AdministrationException>(() =>
            penaltyOffice.ReverseDuesChargeAsync(unit.Id, penaltyLine.Id, correction, default));
        Assert.Equal("dispute.review_required", blockedCorrection.Code);
        var penaltyWaiver = new DecideChargeDisputeRequest(true, "Penalty waived after review.");
        await penaltyOffice.DecideChargeDisputeAsync(penaltyLine.Id, penaltyWaiver, default);
        await penaltyOffice.DecideChargeDisputeAsync(penaltyLine.Id, penaltyWaiver, default);
        var afterPenaltyWaiver = await penaltyOwner.ReadStatementAsync(unit.Id, null, 0, 50, null, default);
        Assert.Equal(450, afterPenaltyWaiver.BalanceCentavos);
        Assert.Equal(-23, afterPenaltyWaiver.PenaltyCreditCentavos);
        Assert.Equal("Waived", Assert.Single(afterPenaltyWaiver.Charges.Items, row => row.Id == penaltyLine.Id).DisputeStatus);
        var penaltyOffset = Assert.Single(afterPenaltyWaiver.Charges.Items, row => row.OriginalChargeId == penaltyLine.Id);
        Assert.True(penaltyOffset.IsPenalty && penaltyOffset.IsDisputeWaiver);
        Assert.Equal(450, (await penaltyOffice.ReadFinanceDashboardAsync(default)).ReceivableCentavos);
        var postingTime = estimateClock.Now;
        estimateClock.Now = estimateClock.Now.AddMonths(1);
        Assert.Equal(23, (await ReadEstimateAsync()).TotalEstimatedCentavos);
        var nextPenalty = await penaltyOffice.ReviewPenaltyRunAsync(default);
        await penaltyOffice.PostPenaltyRunAsync(new PostPenaltyRunRequest(nextPenalty.AssessedOn, nextPenalty.ReviewHash!), default);
        var nextStatement = await penaltyOwner.ReadStatementAsync(unit.Id, null, 0, 50, null, default);
        var nextLine = Assert.Single(nextStatement.Charges.Items, row => row.IsPenalty && row.EntryOn == nextPenalty.AssessedOn);
        var correctedPenalty = await penaltyOffice.ReverseDuesChargeAsync(unit.Id, nextLine.Id, correction, default);
        Assert.Equal(-23, correctedPenalty.AmountCentavos);
        Assert.Equal(correctedPenalty, await penaltyOffice.ReverseDuesChargeAsync(unit.Id, nextLine.Id, correction, default));
        Assert.Equal(450, (await penaltyOffice.ReadFinanceDashboardAsync(default)).ReceivableCentavos);
        estimateClock.Now = postingTime;
        Assert.False(paid.CanPostOfficePayments);
        var ownerPayment = Assert.Single(paid.Charges.Items, item => item.Id == payment.RequestId);
        Assert.Equal("Cash", ownerPayment.PaymentMethod);
        Assert.Null(ownerPayment.InvoiceNumber);
        var dues = Assert.Single(firstPage.Charges.Items);
        using var disputeMainDues = await PostAsync(ownerBrowser, unitUrl + $"/statement/charges/{dues.Id}/dispute",
            new FileChargeDisputeRequest("The unit assessment needs review."));
        Assert.Equal(HttpStatusCode.NoContent, disputeMainDues.StatusCode);
        var decisionPath = disputesPath + $"/{dues.Id}/decision";
        var waiver = new DecideChargeDisputeRequest(true, "The unit assessment should be waived.");
        using var waiverDenied = await PostAsync(ownerBrowser, decisionPath, waiver);
        Assert.Equal(HttpStatusCode.Forbidden, waiverDenied.StatusCode);
        using var waiverAccepted = await PostAsync(board, decisionPath, waiver);
        Assert.Equal(HttpStatusCode.NoContent, waiverAccepted.StatusCode);
        using var waiverReplay = await PostAsync(board, decisionPath, waiver);
        Assert.Equal(HttpStatusCode.NoContent, waiverReplay.StatusCode);
        using var conflictingDecision = await PostAsync(treasurer, decisionPath, waiver with { Waived = false });
        Assert.Equal(HttpStatusCode.Conflict, conflictingDecision.StatusCode);
        var waivedStatement = (await ownerBrowser.GetFromJsonAsync<UnitStatement>(unitUrl + $"/statement?asOf={dueOn:yyyy-MM-dd}"))!;
        var waivedCharge = Assert.Single(waivedStatement.Charges.Items, item => item.Id == dues.Id);
        Assert.Equal("Waived", waivedCharge.DisputeStatus);
        Assert.Equal(waiver.Reason, waivedCharge.DisputeDecisionReason);
        var waiverCredit = Assert.Single(waivedStatement.Charges.Items, item => item.OriginalChargeId == dues.Id);
        Assert.Equal(-1000, waiverCredit.AmountCentavos);
        Assert.True(waiverCredit.IsDisputeWaiver);
        Assert.Equal(-550, waivedStatement.BalanceCentavos);
        Assert.Equal(0, (await ReadEstimateAsync()).TotalEstimatedCentavos);
        var exceptions = association + "/finance-reports/exceptions";
        using var deniedExceptions = await ownerBrowser.GetAsync(exceptions);
        Assert.Equal(HttpStatusCode.Forbidden, deniedExceptions.StatusCode);
        var waivedExceptions = (await board.GetFromJsonAsync<FinanceExceptionPage>(exceptions + "?category=waivers"))!;
        Assert.Equal(2, waivedExceptions.Items.Count);
        Assert.Contains(waivedExceptions.Items, x => x.Kind == "dues_waived" && x.AmountCentavos == -1000 && x.UnitCode == unit.Code);
        Assert.Contains(waivedExceptions.Items, x => x.Kind == "penalty_waived" && x.AmountCentavos == -23 && x.UnitCode == unit.Code);
        var reversalExceptions = (await treasurer.GetFromJsonAsync<FinanceExceptionPage>(exceptions + "?category=reversals"))!;
        Assert.Equal(2, reversalExceptions.Items.Count);
        Assert.Contains(reversalExceptions.Items, x => x.Kind == "dues_reversed" && x.AmountCentavos == -200);
        Assert.Contains(reversalExceptions.Items, x => x.Kind == "penalty_corrected" && x.AmountCentavos == -23);
        var settingsExceptions = (await board.GetFromJsonAsync<FinanceExceptionPage>(exceptions + "?category=settings"))!;
        var rateDecision = Assert.Single(settingsExceptions.Items, x => x.SettingKey == SettingCatalog.MonthlyPenaltyPercent);
        Assert.Equal("setting_approved", rateDecision.Kind);
        Assert.NotNull(rateDecision.EffectiveAt);
        var recordDate = DateOnly.FromDateTime(rateDecision.RecordedAt.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var sameDay = (await board.GetFromJsonAsync<FinanceExceptionPage>(exceptions +
            $"?category=settings&from={recordDate:yyyy-MM-dd}&to={recordDate:yyyy-MM-dd}"))!;
        Assert.Contains(sameDay.Items, x => x.Sequence == rateDecision.Sequence);
        using var invalidRange = await board.GetAsync(exceptions + "?from=2026-12-31&to=2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, invalidRange.StatusCode);
        var firstExceptions = (await board.GetFromJsonAsync<FinanceExceptionPage>(exceptions + "?limit=1"))!;
        Assert.NotNull(firstExceptions.NextCursor);
        using var newSetting = await PostAsync(manager, association + "/settings/billing.grace_days",
            new { value = 5, reason = "routine_update" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, newSetting.StatusCode);
        var nextExceptions = (await board.GetFromJsonAsync<FinanceExceptionPage>(exceptions +
            $"?before={firstExceptions.NextCursor}&through={firstExceptions.Through}"))!;
        Assert.Equal(firstExceptions.Through, nextExceptions.Through);
        Assert.All(nextExceptions.Items, x => Assert.True(x.Sequence < firstExceptions.NextCursor!.Value));
        var freshExceptions = (await board.GetFromJsonAsync<FinanceExceptionPage>(exceptions + "?limit=1"))!;
        Assert.True(Assert.Single(freshExceptions.Items).Sequence > firstExceptions.Through);
        using var revoke = await PostAsync(manager, unitUrl + $"/grants/{ownerGrant.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        using var revoked = await ownerBrowser.GetAsync(unitUrl + "/statement");
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        Assert.Empty((await ownerBrowser.GetFromJsonAsync<ReceivedStatement[]>(inboxPath))!);

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var charge = await context.DuesChargeEntries.SingleAsync(x => x.SpaceId == null);
        Assert.Equal(1000, charge.AmountCentavos);
        Assert.Equal(rate.Id, charge.RateId);
        Assert.Equal(10m, charge.Quantity);
        Assert.Equal(request.Reason, (await context.DuesReversals.SingleAsync(x => x.ChargeId == space.Id)).Reason);
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("dues_charge.reversed")));
        Assert.Equal(3, await context.AuditEvents.CountAsync(x => x.Payload.Contains("charge_dispute.filed")));
        Assert.Equal(3, await context.AuditEvents.CountAsync(x => x.Payload.Contains("charge_dispute.decided")));
        Assert.Single(await context.AuditEvents.Where(x => x.Payload.Contains("statement.delivered")).ToListAsync());
        Assert.Single(await context.AuditEvents.Where(x => x.Payload.Contains("statement_email.completed")).ToListAsync());
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("penalty_run.posted")));
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("penalty_entry.credited")));
        Assert.Equal(2, await context.PenaltyCredits.CountAsync());
        var snapshot = await context.SettingSnapshots.SingleAsync(x => x.Id == receipt.SettingsSnapshotId);
        var saved = JsonSerializer.Deserialize<SettingValueItem[]>(snapshot.Payload, JsonSerializerOptions.Web)!;
        Assert.Equal(4, saved.Single(x => x.Key == "billing.grace_days").Value.GetInt32());
    }

    [Fact]
    public async Task PaymentPlanRequiresCurrentReviewedTermsAndAcceptanceByItsAssignedOwner()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var units = association + "/units";
        var unit = await CreateUnitAsync(administrator, units, "PLAN-1");
        var path = units + $"/{unit.Id}/payment-plan";
        var queue = units + "/payment-plans";
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var ownerBrowser = app.Browser();
        using var login = await LoginAsync(ownerBrowser, owner);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using var assignment = await PostAsync(administrator, units + $"/{unit.Id}/grants",
            new CreateUnitGrantRequest(owner.Id, "Owner", null));
        Assert.Equal(HttpStatusCode.Created, assignment.StatusCode);
        var grant = (await assignment.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        using var import = await UploadWorkbookAsync(administrator, association + $"/imports?asOf={today:yyyy-MM-dd}", Workbook(("PLAN-1", "100.01")));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var opening = Assert.Single((await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(association + "/opening-balances"))!.Items);
        using var signed = await PostAsync(treasurer, association + $"/opening-balances/{opening.Id}/sign-off", new OpeningBalanceDecision(true, null));
        Assert.Equal(HttpStatusCode.OK, signed.StatusCode);
        using var noOffer = await ownerBrowser.GetAsync(path);
        Assert.Equal(HttpStatusCode.NoContent, noOffer.StatusCode);
        using var ownerQueueDenied = await ownerBrowser.GetAsync(queue);
        Assert.Equal(HttpStatusCode.Forbidden, ownerQueueDenied.StatusCode);
        using var denied = await administrator.GetAsync(path + "/terms");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var terms = (await treasurer.GetFromJsonAsync<PaymentPlanTerms>(path + "/terms"))!;
        Assert.Equal(grant.Id, terms.OwnerGrantId);
        Assert.Equal(10001, terms.TotalCentavos);
        Assert.Equal(new DateOnly(today.Year, today.Month, 1).AddMonths(1), terms.FirstDueOn);
        var offer = new OfferPaymentPlanRequest(Guid.NewGuid(), 6, terms.TotalCentavos, terms.FirstDueOn, terms.OwnerGrantId);
        using var invalidTerm = await PostAsync(treasurer, path, offer with { Months = 5 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidTerm.StatusCode);
        using var mismatched = await PostAsync(treasurer, path, offer with { ExpectedTotalCentavos = 9999 });
        Assert.Equal(HttpStatusCode.Conflict, mismatched.StatusCode);
        using var offered = await PostAsync(treasurer, path, offer);
        Assert.Equal(HttpStatusCode.OK, offered.StatusCode);
        using var repeated = await PostAsync(treasurer, path, offer);
        Assert.Equal(offer.Id, (await repeated.Content.ReadFromJsonAsync<PaymentPlanItem>())!.Id);
        Assert.Equal("Awaiting owner acceptance", (await ownerBrowser.GetFromJsonAsync<PaymentPlanItem>(path))!.Status);
        using var alreadyPending = await PostAsync(treasurer, path, offer with { Id = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, alreadyPending.StatusCode);
        var accept = path + $"/{offer.Id}/accept";
        using var wrongAccount = await PostAsync(treasurer, accept, new { });
        Assert.Equal(HttpStatusCode.Forbidden, wrongAccount.StatusCode);
        var earlierPayment = new PostOfficePaymentRequest(Guid.NewGuid(), 100, "Cash", null);
        using var payment = await PostAsync(treasurer, units + $"/{unit.Id}/payments", earlierPayment);
        Assert.Equal(HttpStatusCode.OK, payment.StatusCode);
        using var stale = await PostAsync(ownerBrowser, accept, new { });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("plan.terms_changed", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        using var withdrawn = await PostAsync(treasurer, queue + $"/{offer.Id}/withdraw", new { });
        Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
        using var closed = await PostAsync(ownerBrowser, accept, new { });
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        var fresh = (await treasurer.GetFromJsonAsync<PaymentPlanTerms>(path + "/terms"))!;
        Assert.Equal(9901, fresh.TotalCentavos);
        var updated = offer with { Id = Guid.NewGuid(), ExpectedTotalCentavos = fresh.TotalCentavos };
        using var reoffered = await PostAsync(treasurer, path, updated);
        Assert.Equal(HttpStatusCode.OK, reoffered.StatusCode);
        var newAccept = path + $"/{updated.Id}/accept";
        using var accepted = await PostAsync(ownerBrowser, newAccept, new { });
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        using var retryAcceptance = await PostAsync(ownerBrowser, newAccept, new { });
        Assert.Equal(HttpStatusCode.NoContent, retryAcceptance.StatusCode);
        var listed = (await treasurer.GetFromJsonAsync<AdministrationPage<PaymentPlanItem>>(queue))!.Items;
        Assert.Collection(listed, item => { Assert.Equal("Current", item.Status); Assert.NotNull(item.AcceptedAt); },
            item => Assert.Equal("Withdrawn", item.Status));
        using var cannotWithdraw = await PostAsync(treasurer, queue + $"/{updated.Id}/withdraw", new { });
        Assert.Equal(HttpStatusCode.Conflict, cannotWithdraw.StatusCode);
        var statement = (await ownerBrowser.GetFromJsonAsync<UnitStatement>(units + $"/{unit.Id}/statement"))!;
        Assert.Equal(fresh.TotalCentavos, statement.BalanceCentavos);
        Assert.True(statement.CanReadPaymentPlan);
        var beforePayments = (await ownerBrowser.GetFromJsonAsync<PaymentPlanItem>(path))!.Progress!;
        Assert.Equal(0, beforePayments.PaidCentavos);
        Assert.Equal(9901, beforePayments.RemainingCentavos);
        Assert.Equal(new long[] { 1651, 1650, 1650, 1650, 1650, 1650 }, beforePayments.Installments.Select(x => x.AmountCentavos));
        app.Clock.Now = app.Clock.Now.AddSeconds(1);
        var partial = new PostOfficePaymentRequest(Guid.NewGuid(), 2000, "Check", null);
        using var applied = await PostAsync(treasurer, units + $"/{unit.Id}/payments", partial);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        using var repeatedPayment = await PostAsync(treasurer, units + $"/{unit.Id}/payments", partial);
        Assert.Equal(HttpStatusCode.OK, repeatedPayment.StatusCode);
        var allocation = (await ownerBrowser.GetFromJsonAsync<PaymentPlanItem>(path))!.Progress!;
        Assert.Equal(2000, allocation.PaidCentavos);
        Assert.Equal(1, allocation.CoveredInstallments);
        Assert.Equal(1651, allocation.Installments[0].CoveredCentavos);
        Assert.Equal(349, allocation.Installments[1].CoveredCentavos);
        using var reversed = await PostAsync(treasurer, units + $"/{unit.Id}/payments/{partial.RequestId}/reverse",
            new ReverseOfficePaymentRequest("Check returned"));
        Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
        Assert.Equal(0, (await ownerBrowser.GetFromJsonAsync<PaymentPlanItem>(path))!.Progress!.PaidCentavos);
        using var finalPayment = await PostAsync(treasurer, units + $"/{unit.Id}/payments",
            new PostOfficePaymentRequest(Guid.NewGuid(), 9901, "Cash", null));
        Assert.Equal(HttpStatusCode.OK, finalPayment.StatusCode);
        var completed = (await ownerBrowser.GetFromJsonAsync<PaymentPlanItem>(path))!;
        Assert.Equal("Completed", completed.Status);
        Assert.Equal(6, completed.Progress!.CoveredInstallments);
        Assert.Equal(0, completed.Progress.RemainingCentavos);
        app.Clock.Now = app.Clock.Now.AddSeconds(1);
        using var newBalance = await PostAsync(treasurer, units + $"/{unit.Id}/payments/{earlierPayment.RequestId}/reverse",
            new ReverseOfficePaymentRequest("Correct the earlier unit payment"));
        Assert.Equal(HttpStatusCode.OK, newBalance.StatusCode);
        var successorTerms = (await treasurer.GetFromJsonAsync<PaymentPlanTerms>(path + "/terms"))!;
        Assert.Equal(100, successorTerms.TotalCentavos);
        var successor = new OfferPaymentPlanRequest(Guid.NewGuid(), 3, 100, successorTerms.FirstDueOn, successorTerms.OwnerGrantId);
        using var successorOffered = await PostAsync(treasurer, path, successor);
        Assert.Equal(HttpStatusCode.OK, successorOffered.StatusCode);
        using var successorAccepted = await PostAsync(ownerBrowser, path + $"/{successor.Id}/accept", new { });
        Assert.Equal(HttpStatusCode.NoContent, successorAccepted.StatusCode);
        var history = (await treasurer.GetFromJsonAsync<AdministrationPage<PaymentPlanItem>>(queue))!.Items;
        Assert.Collection(history, item => { Assert.Equal("Current", item.Status); Assert.Equal(0, item.Progress!.PaidCentavos); },
            item => Assert.Equal("Completed", item.Status), item => Assert.Equal("Withdrawn", item.Status));
        using var revoke = await PostAsync(administrator, units + $"/{unit.Id}/grants/{grant.Id}/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        using var accessEnded = await ownerBrowser.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, accessEnded.StatusCode);
        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(3, await context.AuditEvents.CountAsync(x => x.Payload.Contains("payment_plan.offered")));
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("payment_plan.accepted")));
        Assert.Single(await context.AuditEvents.Where(x => x.Payload.Contains("payment_plan.withdrawn")).ToListAsync());
    }

    [Fact]
    public async Task AnnualStatementPackagePreservesSignedEvidenceAndArchivesSupersededReconciliations()
    {
        var treasury = await AdministratorAsync(AssociationRole.Treasurer);
        using var treasurer = treasury.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, treasury.Tenant)).Client;
        using var auditor = (await AdministratorAsync(AssociationRole.AuditCommittee, treasury.Tenant)).Client;
        var year = app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).Year - 1;
        var path = $"/api/v1/associations/{treasury.Tenant}/finance-reports/annual/{year}/reconciliation";
        var status = (await treasurer.GetFromJsonAsync<AnnualReconciliationStatus>(path))!;
        var draft = new SubmitAnnualReconciliation(Guid.NewGuid(), status.LedgerSha256, [
            new AnnualFundInput("Operating", 100, 0, 0, 100, "Operating statement", null),
            new AnnualFundInput("Reserve", 200, 0, 0, 200, "Reserve statement", null)]);
        using var submitted = await PostAsync(treasurer, path, draft);
        Assert.Equal(HttpStatusCode.NoContent, submitted.StatusCode);
        var packages = path + $"/{draft.Id}/packages";
        var id = Guid.NewGuid();
        var statement = "%PDF-1.4\n% synthetic verified financial statement\n%%EOF"u8.ToArray();
        var certification = "%PDF-1.4\n% synthetic certification\n%%EOF"u8.ToArray();
        var auditReport = "%PDF-1.4\n% synthetic audit report\n%%EOF"u8.ToArray();
        async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid packageId, byte[] body, bool includeEvidence = true)
        {
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(packageId.ToString("D")), "packageId");
            form.Add(new ByteArrayContent(body), "statement", "private-source-name.pdf");
            if (includeEvidence)
            {
                form.Add(new ByteArrayContent(certification), "certification", "certification.pdf");
                form.Add(new ByteArrayContent(auditReport), "auditReport", "audit.pdf");
            }
            using var request = new HttpRequestMessage(HttpMethod.Post, packages) { Content = form };
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await client.SendAsync(request);
        }

        using var unsigned = await UploadAsync(treasurer, id, statement);
        Assert.Equal(HttpStatusCode.NotFound, unsigned.StatusCode);
        var decision = new DecideAnnualReconciliation("Signed", "Board resolution 2026-02");
        using var signed = await PostAsync(board, path + $"/{draft.Id}/decision", decision);
        Assert.Equal(HttpStatusCode.NoContent, signed.StatusCode);
        using var forbidden = await UploadAsync(board, id, statement);
        using var invalid = await UploadAsync(treasurer, id, "not a PDF"u8.ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var saved = await UploadAsync(treasurer, id, statement);
        using var retry = await UploadAsync(treasurer, id, statement);
        using var conflict = await UploadAsync(treasurer, id, statement, includeEvidence: false);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var list = (await auditor.GetFromJsonAsync<AnnualStatementPackagePage>(packages))!;
        Assert.True(list.IsCurrent);
        var listed = Assert.Single(list.Items);
        Assert.Equal(id, listed.Id);
        Assert.True(listed.HasCertification && listed.HasAuditReport);

        var download = packages + $"/{id}/download";
        using var file = await PostAsync(auditor, download, new { });
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.True(file.Headers.CacheControl?.NoStore);
        Assert.Equal("application/zip", file.Content.Headers.ContentType?.MediaType);
        var zipBytes = await file.Content.ReadAsByteArrayAsync();
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        Assert.Equal(6, zip.Entries.Count);
        byte[] ReadEntry(string name)
        {
            using var input = zip.GetEntry(name)!.Open();
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }
        Assert.Equal(statement, ReadEntry("verified-financial-statement.pdf"));
        Assert.Equal(certification, ReadEntry("certification-and-attestation.pdf"));
        Assert.Equal(auditReport, ReadEntry("external-audit-report.pdf"));
        Assert.Contains($"{year},,Total,0.00", Encoding.UTF8.GetString(ReadEntry("summation-of-expenses.csv")));
        Assert.Contains("Board resolution 2026-02", Encoding.UTF8.GetString(ReadEntry("signed-fund-reconciliation.csv")));
        using var manifest = JsonDocument.Parse(ReadEntry("manifest.json"));
        Assert.Equal(draft.Id, manifest.RootElement.GetProperty("reconciliationId").GetGuid());
        foreach (var digest in manifest.RootElement.GetProperty("sha256ByFile").EnumerateObject())
        {
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(ReadEntry(digest.Name))), digest.Value.GetString());
        }

        var successor = draft with { Id = Guid.NewGuid() };
        using var newDraft = await PostAsync(treasurer, path, successor);
        using var newSignOff = await PostAsync(board, path + $"/{successor.Id}/decision", decision);
        Assert.Equal(HttpStatusCode.NoContent, newDraft.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, newSignOff.StatusCode);
        Assert.False((await auditor.GetFromJsonAsync<AnnualStatementPackagePage>(packages))!.IsCurrent);
        using var stale = await UploadAsync(treasurer, Guid.NewGuid(), statement);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var archive = await PostAsync(auditor, download, new { });
        Assert.Equal(zipBytes, await archive.Content.ReadAsByteArrayAsync());
        using var wrongSource = await PostAsync(auditor, path + $"/{successor.Id}/packages/{id}/download", new { });
        Assert.Equal(HttpStatusCode.NotFound, wrongSource.StatusCode);

        await using var db = database.CreateContext(treasury.Tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var audit = await db.AuditEvents.SingleAsync(x => x.Payload.Contains("annual_statement.package_prepared"));
        Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(statement)), audit.Payload);
        Assert.DoesNotContain("private-source-name", audit.Payload);
    }

    [Fact]
    public async Task AnnualReconciliationRequiresBalancedFundsAndIndependentCurrentSignOff()
    {
        var treasury = await AdministratorAsync(AssociationRole.Treasurer);
        using var treasurer = treasury.Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, treasury.Tenant)).Client;
        using var auditor = (await AdministratorAsync(AssociationRole.AuditCommittee, treasury.Tenant)).Client;
        await GrantAsync(treasury.User, AssociationRole.BoardMember, treasury.Tenant);
        var currentYear = app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).Year;
        var year = currentYear - 1;
        var association = $"/api/v1/associations/{treasury.Tenant}";
        var reports = association + "/finance-reports/annual";
        var path = reports + $"/{year}/reconciliation";
        using var openYear = await board.GetAsync(reports + $"/{currentYear}/reconciliation");
        using var outside = await board.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/finance-reports/annual/{year}/reconciliation");
        Assert.Equal(HttpStatusCode.BadRequest, openYear.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        var status = (await auditor.GetFromJsonAsync<AnnualReconciliationStatus>(path))!;
        Assert.Empty(status.Revisions);
        var operating = new AnnualFundInput("Operating", 10_000, 0, -500, 9_500, "=treasury-reference", "Transfer to reserve");
        var reserve = new AnnualFundInput("Reserve", 5_000, 0, 500, 5_500, "Reserve statement", "Transfer from operating");
        var draft = new SubmitAnnualReconciliation(Guid.NewGuid(), status.LedgerSha256, [operating, reserve]);
        using var denied = await PostAsync(auditor, path, draft);
        using var incorrect = await PostAsync(treasurer, path, draft with { Funds = [operating with { VerifiedClosingCentavos = 9_501 }, reserve] });
        using var misallocated = await PostAsync(treasurer, path, draft with { Funds = [operating with { CollectionsCentavos = 100, VerifiedClosingCentavos = 9_600 }, reserve] });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, incorrect.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, misallocated.StatusCode);
        using var submitted = await PostAsync(treasurer, path, draft);
        using var replay = await PostAsync(treasurer, path, draft);
        using var duplicate = await PostAsync(treasurer, path, draft with { Id = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NoContent, submitted.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var signed = new DecideAnnualReconciliation("Signed", "Board resolution 01");
        var decision = path + $"/{draft.Id}/decision";
        using var selfReview = await PostAsync(treasurer, decision, signed);
        using var pendingFile = await PostAsync(board, path + $"/{draft.Id}/statement.csv", new { });
        Assert.Equal(HttpStatusCode.Forbidden, selfReview.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, pendingFile.StatusCode);

        async Task RecordLateExpenseAsync(long amount)
        {
            var expense = new SubmitExpenseRequest(Guid.NewGuid(), new DateOnly(year, 12, 31), "Admin and office", "Operating",
                "Synthetic supplies", amount, "%PDF-1.4\n% synthetic receipt\n%%EOF\n"u8.ToArray());
            using var created = await PostAsync(treasurer, association + "/expenses", expense);
            using var approved = await PostAsync(treasurer, association + $"/expenses/{expense.Id}/decision", new DecideExpenseRequest(true, null));
            Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        }

        await RecordLateExpenseAsync(1_200);
        using var staleSign = await PostAsync(board, decision, signed);
        Assert.Equal(HttpStatusCode.Conflict, staleSign.StatusCode);
        status = (await board.GetFromJsonAsync<AnnualReconciliationStatus>(path))!;
        Assert.False(Assert.Single(status.Revisions).MatchesLedger);
        using var returned = await PostAsync(board, decision, new DecideAnnualReconciliation("Returned", "Include the late expense."));
        Assert.Equal(HttpStatusCode.NoContent, returned.StatusCode);
        var revision = new SubmitAnnualReconciliation(Guid.NewGuid(), status.LedgerSha256, [operating with { VerifiedClosingCentavos = 8_300 }, reserve]);
        using var revised = await PostAsync(treasurer, path, revision);
        Assert.Equal(HttpStatusCode.NoContent, revised.StatusCode);
        var revisedDecision = path + $"/{revision.Id}/decision";
        using var approved = await PostAsync(board, revisedDecision, signed);
        using var signReplay = await PostAsync(board, revisedDecision, signed);
        Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, signReplay.StatusCode);
        var filePath = path + $"/{revision.Id}/statement.csv";
        using var file = await PostAsync(auditor, filePath, new { });
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.True(file.Headers.CacheControl?.NoStore);
        var csv = await file.Content.ReadAsStringAsync();
        Assert.Contains("Operating,100.00,0.00,12.00,-5.00,83.00,\"'=treasury-reference\"", csv);
        Assert.Contains("Board resolution 01", csv);
        await RecordLateExpenseAsync(200);
        status = (await auditor.GetFromJsonAsync<AnnualReconciliationStatus>(path))!;
        Assert.False(status.Revisions[0].MatchesLedger);
        using var earlierFile = await PostAsync(auditor, filePath, new { });
        Assert.Equal(csv, await earlierFile.Content.ReadAsStringAsync());

        await using var db = database.CreateContext(treasury.Tenant);
        await using var tx = await db.Database.BeginTransactionAsync();
        var events = await db.AuditEvents.Where(x => x.Payload.Contains("annual_reconciliation.")).ToListAsync();
        Assert.Equal(4, events.Count);
        Assert.DoesNotContain(events, x => x.Payload.Contains("treasury-reference") || x.Payload.Contains("Board resolution 01"));
    }

    [Fact]
    public async Task ExpensesKeepPrivateEvidenceAndUseTheApprovalLimitAtSubmission()
    {
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        var boardAccount = await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant);
        using var board = boardAccount.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var expenses = association + "/expenses";
        var page = (await treasurer.GetFromJsonAsync<ExpensesPage>(expenses))!;
        var reportingMonth = new DateOnly(page.Today.Year, page.Today.Month, 1);
        var boardPackPath = association + "/finance-reports/board-pack.pdf";
        async Task<MonthlyBoardPack> ReadBoardPackAsync(DateOnly month)
        {
            await using var reportDb = database.CreateContext(admin.Tenant);
            return await new UnitAccessAdministration(reportDb, new AdministrationActor(boardAccount.User.Id, true),
                app.Clock, new SettingsResolver(reportDb)).ReadMonthlyBoardPackAsync(month, default);
        }
        Assert.Equal(2_000_000, page.ApprovalLimitCentavos);
        var receipt = "%PDF-1.4\n% synthetic receipt\n%%EOF\n"u8.ToArray();
        var high = new SubmitExpenseRequest(Guid.NewGuid(), page.Today, "Capital project", "Reserve", "Synthetic roofing", 2_000_001, receipt);
        var low = high with { Id = Guid.NewGuid(), Payee = "Synthetic supplies", Fund = "Operating", Category = "Admin and office", AmountCentavos = 2_000_000 };
        using var denied = await PostAsync(board, expenses, high);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var invalid = await PostAsync(treasurer, expenses, high with { Evidence = [0, 1, 2] });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var submitted = await PostAsync(treasurer, expenses, high);
        Assert.Equal(HttpStatusCode.NoContent, submitted.StatusCode);
        using var replay = await PostAsync(treasurer, expenses, high);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        using var conflict = await PostAsync(treasurer, expenses, high with { AmountCentavos = high.AmountCentavos + 1 });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var boundary = await PostAsync(treasurer, expenses, low);
        Assert.Equal(HttpStatusCode.NoContent, boundary.StatusCode);
        var boardQueue = (await board.GetFromJsonAsync<ExpensesPage>(expenses + "?boardQueue=true"))!;
        var waiting = Assert.Single(boardQueue.Expenses.Items);
        Assert.Equal(high.Id, waiting.Id);
        Assert.Equal("Reserve", waiting.Fund);
        Assert.Equal("Needs board approval", waiting.Status);
        Assert.True(waiting.CanDecide);
        var awaitingExpense = await ReadBoardPackAsync(reportingMonth);
        Assert.Equal(2, awaitingExpense.OpenItems.Expenses);
        Assert.Equal(0, awaitingExpense.ApprovedExpensesCentavos);
        var budgets = association + "/budgets";
        Assert.Empty((await board.GetFromJsonAsync<BudgetReport>(budgets))!.Actuals);
        using var evidence = await board.GetAsync(expenses + $"/{high.Id}/evidence");
        Assert.Equal(HttpStatusCode.OK, evidence.StatusCode);
        Assert.Equal("attachment", evidence.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(evidence.Headers.CacheControl?.NoStore);
        Assert.Equal(receipt, await evidence.Content.ReadAsByteArrayAsync());
        using var privateEvidence = await manager.GetAsync(expenses + $"/{high.Id}/evidence");
        Assert.Equal(HttpStatusCode.Forbidden, privateEvidence.StatusCode);

        using var proposal = await PostAsync(manager, association + "/settings/" + SettingCatalog.ExpenseApprovalLimit,
            new { value = 30000, reason = "board_decision" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, proposal.StatusCode);
        var revision = (await proposal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        using var approvedLimit = await PostAsync(board, association + $"/settings/versions/{revision.Id}/decision", new { approved = true });
        Assert.Equal(HttpStatusCode.OK, approvedLimit.StatusCode);
        var newPage = (await treasurer.GetFromJsonAsync<ExpensesPage>(expenses))!;
        Assert.Equal(3_000_000, newPage.ApprovalLimitCentavos);
        Assert.Equal(2_000_000, Assert.Single(newPage.Expenses.Items, row => row.Id == high.Id).ApprovalLimitCentavos);
        var decision = new DecideExpenseRequest(true, null);
        using var wrongOfficer = await PostAsync(treasurer, expenses + $"/{high.Id}/decision", decision);
        Assert.Equal(HttpStatusCode.Forbidden, wrongOfficer.StatusCode);
        using var boardApproval = await PostAsync(board, expenses + $"/{high.Id}/decision", decision);
        Assert.Equal(HttpStatusCode.NoContent, boardApproval.StatusCode);
        using var repeatedDecision = await PostAsync(board, expenses + $"/{high.Id}/decision", decision);
        Assert.Equal(HttpStatusCode.NoContent, repeatedDecision.StatusCode);
        using var withoutReason = await PostAsync(treasurer, expenses + $"/{low.Id}/decision", new DecideExpenseRequest(false, null));
        Assert.Equal(HttpStatusCode.BadRequest, withoutReason.StatusCode);
        using var rejected = await PostAsync(treasurer, expenses + $"/{low.Id}/decision", new DecideExpenseRequest(false, "Duplicate receipt"));
        Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);
        var decisions = (await treasurer.GetFromJsonAsync<ExpensesPage>(expenses))!.Expenses.Items;
        Assert.Collection(decisions, row => { Assert.Equal("Rejected", row.Status); Assert.Equal("Duplicate receipt", row.DecisionReason); },
            row => Assert.Equal("Approved", row.Status));

        var proposalRequest = new ProposeBudgetRequest(Guid.NewGuid(), page.Today.Year,
            [new("Reserve", "Capital project", 2_500_000), new("Operating", "Admin and office", 50_000)]);
        using var inaccessibleBudget = await manager.GetAsync(budgets);
        Assert.Equal(HttpStatusCode.Forbidden, inaccessibleBudget.StatusCode);
        using var duplicateAllocation = await PostAsync(treasurer, budgets,
            proposalRequest with { Lines = [proposalRequest.Lines[0], proposalRequest.Lines[0]] });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateAllocation.StatusCode);
        using var proposedBudget = await PostAsync(treasurer, budgets, proposalRequest);
        Assert.Equal(HttpStatusCode.NoContent, proposedBudget.StatusCode);
        using var replayedBudget = await PostAsync(treasurer, budgets, proposalRequest with { Lines = proposalRequest.Lines.Reverse().ToArray() });
        Assert.Equal(HttpStatusCode.NoContent, replayedBudget.StatusCode);
        using var conflictingBudget = await PostAsync(treasurer, budgets, proposalRequest with { Id = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, conflictingBudget.StatusCode);
        var beforeBoard = (await board.GetFromJsonAsync<BudgetReport>(budgets))!;
        Assert.Null(beforeBoard.Approved);
        Assert.Equal(proposalRequest.Id, beforeBoard.Pending!.Id);
        Assert.True(beforeBoard.Pending.CanDecide);
        var awaitingBudget = await ReadBoardPackAsync(reportingMonth);
        Assert.False(awaitingBudget.HasApprovedBudget);
        Assert.Equal(1, awaitingBudget.OpenItems.Budgets);
        Assert.Equal(new BudgetLine("Reserve", "Capital project", 2_000_001), Assert.Single(beforeBoard.Actuals));
        Assert.Empty((await board.GetFromJsonAsync<BudgetReport>(budgets + $"?year={page.Today.Year - 1}"))!.Actuals);

        async Task<HttpResponseMessage> ApproveBudgetAsync(HttpClient client)
        {
            var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
            using var request = new HttpRequestMessage(HttpMethod.Post, budgets + $"/{proposalRequest.Id}/approve")
            {
                Content = new ByteArrayContent(receipt)
            };
            request.Content.Headers.ContentType = new("application/pdf");
            request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
            return await client.SendAsync(request);
        }

        using var treasurerApproval = await ApproveBudgetAsync(treasurer);
        Assert.Equal(HttpStatusCode.Forbidden, treasurerApproval.StatusCode);
        using var approvedBudget = await ApproveBudgetAsync(board);
        Assert.Equal(HttpStatusCode.NoContent, approvedBudget.StatusCode);
        using var replayedApproval = await ApproveBudgetAsync(board);
        Assert.Equal(HttpStatusCode.NoContent, replayedApproval.StatusCode);
        using var resolution = await treasurer.GetAsync(budgets + $"/{proposalRequest.Id}/resolution");
        Assert.Equal(receipt, await resolution.Content.ReadAsByteArrayAsync());
        var revisionRequest = proposalRequest with { Id = Guid.NewGuid(), Lines = [new BudgetLine("Reserve", "Capital project", 3_000_000)] };
        using var revised = await PostAsync(treasurer, budgets, revisionRequest);
        Assert.Equal(HttpStatusCode.NoContent, revised.StatusCode);
        var beforeRevision = (await treasurer.GetFromJsonAsync<BudgetReport>(budgets))!;
        Assert.Equal(proposalRequest.Id, beforeRevision.Approved!.Id);
        Assert.Equal(revisionRequest.Id, beforeRevision.Pending!.Id);
        using var decline = await PostAsync(board, budgets + $"/{revisionRequest.Id}/decline", new DeclineBudgetRequest("Review the capital estimate."));
        Assert.Equal(HttpStatusCode.NoContent, decline.StatusCode);
        var afterRevision = (await treasurer.GetFromJsonAsync<BudgetReport>(budgets))!;
        Assert.Equal(proposalRequest.Id, afterRevision.Approved!.Id);
        Assert.Null(afterRevision.Pending);
        Assert.Equal("Review the capital estimate.", afterRevision.LatestDecline!.DeclineReason);

        var unit = await CreateUnitAsync(manager, association + "/units", "REPORT-1");
        var payments = association + $"/units/{unit.Id}/payments";
        var cash = new PostOfficePaymentRequest(Guid.NewGuid(), 500, "Cash", null);
        var check = new PostOfficePaymentRequest(Guid.NewGuid(), 200, "Check", null);
        using var cashRecorded = await PostAsync(treasurer, payments, cash);
        Assert.Equal(HttpStatusCode.OK, cashRecorded.StatusCode);
        using var checkRecorded = await PostAsync(treasurer, payments, check);
        Assert.Equal(HttpStatusCode.OK, checkRecorded.StatusCode);
        using var checkReversed = await PostAsync(treasurer, payments + $"/{check.RequestId}/reverse", new ReverseOfficePaymentRequest("Returned check"));
        Assert.Equal(HttpStatusCode.OK, checkReversed.StatusCode);
        var reports = association + "/finance-reports";
        using var privateReport = await manager.GetAsync(reports + "/annual");
        Assert.Equal(HttpStatusCode.Forbidden, privateReport.StatusCode);
        var activity = (await board.GetFromJsonAsync<AnnualFinanceActivity>(reports + "/annual"))!;
        Assert.Equal(page.Today, activity.Through);
        Assert.Equal(500, activity.NetCollectionsCentavos);
        Assert.Equal(2_000_001, activity.ApprovedExpensesCentavos);
        Assert.Equal(new FinanceReportExpense("Reserve", "Capital project", high.AmountCentavos), Assert.Single(activity.Expenses));
        Assert.Equal(new FinanceReportMonth(new DateOnly(page.Today.Year, page.Today.Month, 1), 700, -200, 500, high.AmountCentavos),
            activity.Months[^1]);
        var member = await CreateUserAsync();
        await GrantAsync(member, AssociationRole.Owner, admin.Tenant);
        using var ownerBrowser = app.Browser();
        using var memberLogin = await LoginAsync(ownerBrowser, member);
        Assert.Equal(HttpStatusCode.NoContent, memberLogin.StatusCode);
        var transparency = association + "/transparency/summary";
        using var memberSummary = await ownerBrowser.GetAsync(transparency);
        Assert.Equal(HttpStatusCode.OK, memberSummary.StatusCode);
        Assert.True(memberSummary.Headers.CacheControl?.NoStore);
        var summary = (await memberSummary.Content.ReadFromJsonAsync<TransparencySummary>())!;
        Assert.Equal(page.Today, summary.AsOf);
        Assert.Equal(500, summary.NetCollectionsCentavos);
        Assert.Equal(high.AmountCentavos, summary.ApprovedExpensesCentavos);
        Assert.Equal(new TransparencyExpense("Capital project", high.AmountCentavos), Assert.Single(summary.Expenses));
        using var summaryJson = JsonDocument.Parse(await memberSummary.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "approvedExpensesCentavos", "asOf", "assessedUnits", "expenses", "fullyPaidUnits",
            "netCollectionsCentavos", "receivablesCentavos" }, summaryJson.RootElement.EnumerateObject().Select(x => x.Name).Order());
        Assert.Equal(new[] { "amountCentavos", "category" },
            summaryJson.RootElement.GetProperty("expenses")[0].EnumerateObject().Select(x => x.Name).Order());
        using var crossAssociationSummary = await ownerBrowser.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/transparency/summary");
        Assert.Equal(HttpStatusCode.Forbidden, crossAssociationSummary.StatusCode);
        var priorActivity = (await board.GetFromJsonAsync<AnnualFinanceActivity>(reports + $"/annual?year={page.Today.Year - 1}"))!;
        Assert.Equal(12, priorActivity.Months.Count);
        Assert.Equal(0, priorActivity.NetCollectionsCentavos);
        Assert.Empty(priorActivity.Expenses);
        using var future = await board.GetAsync(reports + $"/annual?year={page.Today.Year + 1}");
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        using var privateExport = await PostAsync(manager, reports + "/collections.csv", new { });
        Assert.Equal(HttpStatusCode.Forbidden, privateExport.StatusCode);
        using var csv = await PostAsync(board, reports + $"/collections.csv?year={page.Today.Year}", new { });
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.True(csv.Headers.CacheControl?.NoStore);
        Assert.Contains($"collections-{page.Today.Year}.csv", csv.Content.Headers.ContentDisposition!.ToString());
        Assert.Contains(FormattableString.Invariant($"{page.Today:yyyy-MM},{page.Today:yyyy-MM-dd},7.00,-2.00,5.00\r\n"),
            await csv.Content.ReadAsStringAsync());
        var pack = await ReadBoardPackAsync(reportingMonth);
        Assert.True(pack.HasApprovedBudget);
        Assert.Equal((700L, -200L, 500L, high.AmountCentavos),
            (pack.GrossCollectionsCentavos, pack.CollectionAdjustmentsCentavos, pack.NetCollectionsCentavos, pack.ApprovedExpensesCentavos));
        Assert.Equal(new BoardPackOpenItems(0, 0, 0, 0, 0), pack.OpenItems);
        Assert.Contains(new BoardPackBudgetLine("Reserve", "Capital project", 2_500_000, high.AmountCentavos), pack.BudgetLines);
        var priorPack = await ReadBoardPackAsync(reportingMonth.AddMonths(-1));
        Assert.Equal(reportingMonth.AddDays(-1), priorPack.Through);
        Assert.Equal(0, priorPack.NetCollectionsCentavos);
        Assert.Equal(0, priorPack.ApprovedExpensesCentavos);
        using var privatePack = await PostAsync(manager, boardPackPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, privatePack.StatusCode);
        using var futurePack = await PostAsync(board, boardPackPath + $"?month={reportingMonth.AddMonths(1):yyyy-MM-dd}", new { });
        Assert.Equal(HttpStatusCode.BadRequest, futurePack.StatusCode);
        using var pdf = await PostAsync(board, boardPackPath + $"?month={reportingMonth:yyyy-MM-dd}", new { });
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.True(pdf.Headers.CacheControl?.NoStore);
        Assert.Contains($"board-pack-{reportingMonth:yyyy-MM}.pdf", pdf.Content.Headers.ContentDisposition!.ToString());
        var pdfBytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.True(pdfBytes.AsSpan().StartsWith("%PDF-"u8));
        if (Environment.GetEnvironmentVariable("KOMUNIDAD_BOARD_PACK_SAMPLE") is { Length: > 0 } sample)
            await File.WriteAllBytesAsync(sample, pdfBytes);

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("expense.recorded")));
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("expense.decided")));
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("budget.proposed")));
        Assert.Equal(2, await context.AuditEvents.CountAsync(x => x.Payload.Contains("budget.decided")));
        Assert.Single(await context.AuditEvents.Where(x => x.Payload.Contains("finance_report.exported")).ToListAsync());
    }

    [Fact]
    public async Task OfficePaymentsRespectRoleAndStatementCutoffAndDoNotDuplicateOnRetry()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        using var manager = (await AdministratorAsync(AssociationRole.PropertyManager, admin.Tenant)).Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(administrator, association + "/units", "PAYMENTS-1");
        var unitPath = association + $"/units/{unit.Id}";
        var paymentPath = unitPath + "/payments";
        var workspace = (await manager.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(workspace.CanPostOfficePayments);
        var before = (await manager.GetFromJsonAsync<UnitStatement>(unitPath + "/statement"))!;
        Assert.True(before.CanPostOfficePayments);
        app.Clock.Now = app.Clock.Now.AddSeconds(1);

        var cash = new PostOfficePaymentRequest(Guid.NewGuid(), 49, "Cash", " 000124 ");
        using var denied = await PostAsync(administrator, paymentPath, cash);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var invalidAmount = await PostAsync(treasurer, paymentPath, cash with { AmountCentavos = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidAmount.StatusCode);
        using var invalidMethod = await PostAsync(treasurer, paymentPath, cash with { Method = "Transfer" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidMethod.StatusCode);
        using var wrongUnit = await PostAsync(treasurer, association + $"/units/{Guid.NewGuid()}/payments", cash);
        Assert.Equal(HttpStatusCode.NotFound, wrongUnit.StatusCode);

        var results = await Task.WhenAll(PostAsync(treasurer, paymentPath, cash), PostAsync(treasurer, paymentPath, cash));
        foreach (var result in results)
        {
            using var response = result;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var receipt = (await response.Content.ReadFromJsonAsync<OfficePaymentItem>())!;
            Assert.Equal(cash.RequestId, receipt.Id);
            Assert.Equal("000124", receipt.InvoiceNumber);
        }
        using var conflict = await PostAsync(treasurer, paymentPath, cash with { AmountCentavos = 50 });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var check = new PostOfficePaymentRequest(Guid.NewGuid(), 501, "Check", null);
        using var postedCheck = await PostAsync(manager, paymentPath, check);
        Assert.Equal(HttpStatusCode.OK, postedCheck.StatusCode);
        var checkReceipt = (await postedCheck.Content.ReadFromJsonAsync<OfficePaymentItem>())!;
        var through = Uri.EscapeDataString(before.Through.ToString("O", CultureInfo.InvariantCulture));
        var prior = (await manager.GetFromJsonAsync<UnitStatement>(unitPath +
            $"/statement?asOf={checkReceipt.ReceivedOn:yyyy-MM-dd}&through={through}"))!;
        Assert.Empty(prior.Charges.Items);
        var first = (await manager.GetFromJsonAsync<UnitStatement>(unitPath + "/statement?limit=1"))!;
        Assert.Equal(-550, first.PaymentCentavos);
        Assert.Equal(-550, first.BalanceCentavos);
        var item = Assert.Single(first.Charges.Items);
        Assert.Equal(item.AmountCentavos, item.BalanceCentavos);
        Assert.False(item.CanReverse);
        through = Uri.EscapeDataString(first.Through.ToString("O", CultureInfo.InvariantCulture));
        var next = (await manager.GetFromJsonAsync<UnitStatement>(unitPath +
            $"/statement?asOf={first.AsOf:yyyy-MM-dd}&through={through}&limit=1&after={first.Charges.NextCursor}"))!;
        var second = Assert.Single(next.Charges.Items);
        Assert.Equal(-550, second.BalanceCentavos);
        Assert.NotEqual(item.PaymentMethod, second.PaymentMethod);
        Assert.Equal("000124", Assert.Single(new[] { item, second }, entry => entry.PaymentMethod == "Cash").InvoiceNumber);

        var eligible = (await treasurer.GetFromJsonAsync<UnitStatement>(unitPath + "/statement"))!;
        Assert.True(Assert.Single(eligible.Charges.Items, entry => entry.Id == check.RequestId).CanReverse);
        app.Clock.Now = app.Clock.Now.AddSeconds(1);
        var reversePath = paymentPath + $"/{check.RequestId}/reverse";
        var reversalRequest = new ReverseOfficePaymentRequest("Check returned");
        using var managerDenied = await PostAsync(manager, reversePath, reversalRequest);
        Assert.Equal(HttpStatusCode.Forbidden, managerDenied.StatusCode);
        using var missingReason = await PostAsync(treasurer, reversePath, new ReverseOfficePaymentRequest(" "));
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        using var missingPayment = await PostAsync(treasurer, paymentPath + $"/{Guid.NewGuid()}/reverse", reversalRequest);
        Assert.Equal(HttpStatusCode.NotFound, missingPayment.StatusCode);
        var reversals = await Task.WhenAll(PostAsync(treasurer, reversePath, reversalRequest), PostAsync(treasurer, reversePath, reversalRequest));
        foreach (var result in reversals)
        {
            using var response = result;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var receipt = (await response.Content.ReadFromJsonAsync<OfficePaymentReversalItem>())!;
            Assert.Equal(check.RequestId, receipt.PaymentId);
            Assert.Equal(501, receipt.AmountCentavos);
        }
        using var changedReason = await PostAsync(treasurer, reversePath, new ReverseOfficePaymentRequest("Duplicate entry"));
        Assert.Equal(HttpStatusCode.Conflict, changedReason.StatusCode);
        var previous = (await treasurer.GetFromJsonAsync<UnitStatement>(unitPath +
            $"/statement?asOf={eligible.AsOf:yyyy-MM-dd}&through={through}"))!;
        Assert.Equal(-550, previous.BalanceCentavos);
        Assert.False(Assert.Single(previous.Charges.Items, entry => entry.Id == check.RequestId).PaymentReversed);
        var corrected = (await treasurer.GetFromJsonAsync<UnitStatement>(unitPath + "/statement"))!;
        Assert.Equal(-550, corrected.PaymentCentavos);
        Assert.Equal(501, corrected.PaymentReversalCentavos);
        Assert.Equal(-49, corrected.BalanceCentavos);
        var original = Assert.Single(corrected.Charges.Items, entry => entry.Id == check.RequestId);
        Assert.True(original.PaymentReversed);
        Assert.False(original.CanReverse);
        Assert.Equal(-501, original.AmountCentavos);
        var offset = Assert.Single(corrected.Charges.Items, entry => entry.OriginalPaymentId == check.RequestId);
        Assert.Equal(501, offset.AmountCentavos);
        Assert.Equal(-49, offset.BalanceCentavos);

        await using var stored = database.CreateContext(admin.Tenant);
        await using var transaction = await stored.Database.BeginTransactionAsync();
        Assert.Equal(2, await stored.OfficePayments.CountAsync());
        var audit = await stored.AuditEvents.Where(x => x.Payload.Contains("office_payment.posted")).ToListAsync();
        Assert.Equal(2, audit.Count);
        Assert.All(audit, row => Assert.DoesNotContain("000124", row.Payload));
        Assert.Equal(reversalRequest.Reason, (await stored.OfficePaymentReversals.SingleAsync()).Reason);
        var reversalAudit = await stored.AuditEvents.SingleAsync(x => x.Payload.Contains("office_payment.reversed"));
        Assert.Contains(check.RequestId.ToString(), reversalAudit.Payload);
        Assert.DoesNotContain(reversalRequest.Reason, reversalAudit.Payload);
    }

    [Fact]
    public async Task CheckoutReviewUsesResidentLedgerAndEffectiveFeePolicy()
    {
        using var gateway = new SyntheticPayMongoHandler();
        app.PayMongoHandler = gateway;
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, admin.Tenant)).Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, owner);
        login.EnsureSuccessStatusCode();

        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(manager, association + "/units", "QUOTE-1");
        var other = await CreateUnitAsync(manager, association + "/units", "OTHER-UNIT");
        var unitPath = association + $"/units/{unit.Id}";
        var review = unitPath + "/checkout/review";
        using var granted = await PostAsync(manager, unitPath + "/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        granted.EnsureSuccessStatusCode();

        var settings = app.Services.GetRequiredService<IConfiguration>();
        var policy = $"CheckoutReview:Associations:{admin.Tenant:D}";
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        using var opening = await UploadWorkbookAsync(manager, association + $"/imports?asOf={today:yyyy-MM-dd}", Workbook((unit.Code, "20.00")));
        opening.EnsureSuccessStatusCode();
        var entry = Assert.Single((await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(association + "/opening-balances"))!.Items);
        using var signed = await PostAsync(treasurer, association + $"/opening-balances/{entry.Id}/sign-off", new OpeningBalanceDecision(true, null));
        signed.EnsureSuccessStatusCode();
        using var unconfigured = await resident.GetAsync(review);
        Assert.True(unconfigured.Headers.CacheControl?.NoStore);
        var fallback = (await unconfigured.Content.ReadFromJsonAsync<CheckoutReview>())!;
        Assert.Empty(fallback.Methods);
        Assert.Equal(2000, fallback.BalanceCentavos);
        settings[policy + ":Methods:qrph:Enabled"] = "true";
        settings[policy + ":Methods:gcash:Enabled"] = "true";
        settings[policy + ":Methods:card:Enabled"] = "true";
        settings[policy + ":FeeScheduleVersion"] = "synthetic-board-review";
        var band = policy + ":Methods:qrph:FeeBands:0";
        settings[band + ":MinCentavos"] = "500";
        settings[band + ":MaxCentavos"] = "2000";
        settings[band + ":FeeCentavos"] = "175";
        var off = (await resident.GetFromJsonAsync<CheckoutReview>(review))!;
        Assert.Equal(3, off.Methods.Count);
        Assert.All(off.Methods, option => Assert.Equal(0, option.FeeCentavos));
        Assert.Null(off.FeeScheduleVersion);

        using var feeProposal = await PostAsync(manager, association + "/settings/payments.convenience_fee_enabled",
            new { value = true, reason = "board_decision" }, HttpMethod.Put);
        feeProposal.EnsureSuccessStatusCode();
        var proposal = (await feeProposal.Content.ReadFromJsonAsync<SettingHistoryItem>())!;
        var token = await board.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        using var approvalRequest = new HttpRequestMessage(HttpMethod.Post, association + $"/settings/versions/{proposal.Id}/approval-with-resolution")
        {
            Content = new ByteArrayContent("%PDF-1.4\n% synthetic approval\n%%EOF\n"u8.ToArray())
        };
        approvalRequest.Content.Headers.ContentType = new("application/pdf");
        approvalRequest.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        using var approved = await board.SendAsync(approvalRequest);
        approved.EnsureSuccessStatusCode();
        var quote = (await resident.GetFromJsonAsync<CheckoutReview>(review + "?amountCentavos=1500"))!;
        Assert.Equal("QUOTE-1", quote.UnitCode);
        Assert.Equal("synthetic-board-review", quote.FeeScheduleVersion);
        Assert.Equal(1500, quote.AmountCentavos);
        Assert.Equal(new CheckoutMethodQuote("qrph", 175, 1675), Assert.Single(quote.Methods));
        Assert.Empty((await resident.GetFromJsonAsync<CheckoutReview>(review + "?amountCentavos=499"))!.Methods);
        using var excessive = await resident.GetAsync(review + "?amountCentavos=2001");
        Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
        using var noGrant = await resident.GetAsync(association + $"/units/{other.Id}/checkout/review");
        Assert.Equal(HttpStatusCode.NotFound, noGrant.StatusCode);
        using var staff = await manager.GetAsync(review);
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);

        var sandbox = unitPath + "/checkout/sandbox";
        var start = new StartSandboxCheckout(Guid.NewGuid(), "qrph", quote.AmountCentavos, 175, quote.FeeScheduleVersion);
        var sandboxConfig = $"CheckoutSandbox:Associations:{admin.Tenant:D}";
        settings[sandboxConfig + ":MerchantMode"] = "AssociationOwned";
        settings[sandboxConfig + ":PublicOrigin"] = "https://pilot.example.test";
        settings[sandboxConfig + ":SecretKey"] = "sk_live_synthetic";
        using var disabled = await PostAsync(resident, sandbox, start);
        Assert.Equal(HttpStatusCode.Conflict, disabled.StatusCode);
        Assert.Equal(0, gateway.Calls);
        settings[sandboxConfig + ":SecretKey"] = "sk_test_synthetic";
        Assert.True((await resident.GetFromJsonAsync<CheckoutReview>(review))!.SandboxAvailable);
        using var changed = await PostAsync(resident, sandbox, start with { FeeCentavos = 174 });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using var forbidden = await PostAsync(manager, sandbox, start);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(0, gateway.Calls);

        using var opened = await PostAsync(resident, sandbox, start);
        opened.EnsureSuccessStatusCode();
        Assert.True(opened.Headers.CacheControl?.NoStore);
        var pending = (await opened.Content.ReadFromJsonAsync<SandboxCheckoutStatus>())!;
        Assert.Equal(new SandboxCheckoutStatus(start.Id, "Ready", "https://checkout.paymongo.com/cs_synthetic"), pending);
        Assert.Equal($"https://pilot.example.test/onboarding/?association={admin.Tenant:D}&sandboxUnit={unit.Id:D}&sandboxAttempt={start.Id:D}",
            gateway.Attributes.GetProperty("success_url").GetString());
        Assert.Equal(gateway.Attributes.GetProperty("success_url").GetString(), gateway.Attributes.GetProperty("cancel_url").GetString());
        Assert.Equal(start.Id.ToString("N"), gateway.Attributes.GetProperty("reference_number").GetString());
        Assert.Equal("qrph", Assert.Single(gateway.Attributes.GetProperty("payment_method_types").EnumerateArray()).GetString());
        Assert.Equal(new[] { 1500, 175 }, gateway.Attributes.GetProperty("line_items").EnumerateArray()
            .Select(item => item.GetProperty("amount").GetInt32()).ToArray());
        Assert.False(gateway.Attributes.GetProperty("pass_on_fees").GetBoolean());
        Assert.Equal(pending, await resident.GetFromJsonAsync<SandboxCheckoutStatus>(sandbox + "/" + start.Id));
        using var otherUnit = await resident.GetAsync(association + $"/units/{other.Id}/checkout/sandbox/{start.Id}");
        Assert.Equal(HttpStatusCode.NotFound, otherUnit.StatusCode);

        using var absorbed = await PostAsync(manager, association + "/settings/payments.association_absorbs_fee",
            new { value = true, reason = "policy_change" }, HttpMethod.Put);
        absorbed.EnsureSuccessStatusCode();
        var after = (await resident.GetFromJsonAsync<CheckoutReview>(review + "?amountCentavos=1000"))!;
        Assert.All(after.Methods, option => Assert.Equal(1000, option.TotalCentavos));
        Assert.Equal(3, after.Methods.Count);
        using var replayed = await PostAsync(resident, sandbox, start);
        replayed.EnsureSuccessStatusCode();
        Assert.Equal(pending, await replayed.Content.ReadFromJsonAsync<SandboxCheckoutStatus>());
        Assert.Equal(1, gateway.Calls);
        gateway.LiveResponse = true;
        var liveAttempt = new StartSandboxCheckout(Guid.NewGuid(), "qrph", 1000, 0, null);
        using var rejected = await PostAsync(resident, sandbox, liveAttempt);
        rejected.EnsureSuccessStatusCode();
        Assert.Equal(new SandboxCheckoutStatus(liveAttempt.Id, "Unconfirmed", null),
            await rejected.Content.ReadFromJsonAsync<SandboxCheckoutStatus>());
        using var retried = await PostAsync(resident, sandbox, liveAttempt);
        retried.EnsureSuccessStatusCode();
        Assert.Equal(2, gateway.Calls);

        const string webhookSecret = "synthetic-webhook-signing-secret";
        settings[sandboxConfig + ":WebhookSecret"] = webhookSecret;
        using var webhook = app.Browser("pilot.example.test");
        var webhookPath = $"/webhooks/paymongo/sandbox/{admin.Tenant:D}";
        var signatureTime = app.Clock.Now.ToUnixTimeSeconds();
        string Payload(string eventId, long amount = 1675, string payment = "pay_synthetic", string session = "cs_synthetic", bool live = false)
            => JsonSerializer.Serialize(new { data = new { id = eventId, type = "event", attributes = new
            {
                livemode = live, type = "checkout_session.payment.paid", data = new
                {
                    id = session, type = "checkout_session", attributes = new
                    {
                        reference_number = start.Id.ToString("N"),
                        payments = new[] { new { id = payment, type = "payment", attributes = new
                        {
                            amount, currency = "PHP", status = "paid", source = new { type = "qrph" }
                        } } }
                    }
                }
            } } });
        async Task<HttpStatusCode> DeliverAsync(string body, long timestamp, string signatureField = "te", string secret = webhookSecret)
        {
            var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(timestamp + "." + body)));
            using var request = new HttpRequestMessage(HttpMethod.Post, webhookPath) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Add("Paymongo-Signature", $"t={timestamp},{signatureField}={signature}");
            using var response = await webhook.SendAsync(request);
            return response.StatusCode;
        }
        var paid = Payload("evt_synthetic");
        Assert.Equal(HttpStatusCode.Unauthorized, await DeliverAsync(paid, signatureTime, secret: "incorrect-secret"));
        Assert.Equal(HttpStatusCode.Unauthorized, await DeliverAsync(paid, signatureTime - 301));
        Assert.Equal(HttpStatusCode.Unauthorized, await DeliverAsync(paid, signatureTime, signatureField: "li"));
        Assert.Equal(HttpStatusCode.BadRequest, await DeliverAsync(Payload("evt_live", live: true), signatureTime));
        Assert.Equal(HttpStatusCode.Conflict, await DeliverAsync(Payload("evt_wrong_amount", amount: 1676), signatureTime));
        Assert.Equal(HttpStatusCode.Conflict, await DeliverAsync(Payload("evt_wrong_session", session: "cs_other"), signatureTime));
        Assert.Equal(pending, await resident.GetFromJsonAsync<SandboxCheckoutStatus>(sandbox + "/" + start.Id));
        var deliveries = await Task.WhenAll(DeliverAsync(paid, signatureTime), DeliverAsync(paid, signatureTime));
        Assert.All(deliveries, status => Assert.Equal(HttpStatusCode.NoContent, status));
        Assert.Equal(HttpStatusCode.NoContent, await DeliverAsync(Payload("evt_synonymous"), signatureTime));
        Assert.Equal(HttpStatusCode.Conflict, await DeliverAsync(Payload("evt_second_payment", payment: "pay_other"), signatureTime));
        var verified = (await resident.GetFromJsonAsync<SandboxCheckoutStatus>(sandbox + "/" + start.Id))!;
        Assert.Equal("Verified", verified.Status);
        Assert.Null(verified.CheckoutUrl);
        Assert.Equal(start.Id, verified.Acknowledgment?.Reference);
        Assert.Equal(1500, verified.Acknowledgment?.AmountCentavos);
        Assert.Equal(175, verified.Acknowledgment?.FeeCentavos);
        Assert.Equal(2000, (await resident.GetFromJsonAsync<UnitStatement>(unitPath + "/statement"))!.BalanceCentavos);
    }

    private sealed class SyntheticPayMongoHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public JsonElement Attributes { get; private set; }
        public bool LiveResponse { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("https://api.paymongo.com/v2/checkout_sessions", request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
            Assert.Equal("sk_test_synthetic:",
                Encoding.ASCII.GetString(Convert.FromBase64String(request.Headers.Authorization.Parameter!)));
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Attributes = body.RootElement.GetProperty("data").GetProperty("attributes").Clone();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { data = new { id = "cs_synthetic", attributes = new
                {
                    livemode = LiveResponse,
                    checkout_url = "https://checkout.paymongo.com/cs_synthetic"
                } } })
            };
        }
    }

    [Fact]
    public async Task ResidentYearEndExportSeparatesPriorBalanceFromCurrentActivity()
    {
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        using var login = await LoginAsync(resident, owner);
        login.EnsureSuccessStatusCode();

        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(manager, association + "/units", "YEAR-01");
        var other = await CreateUnitAsync(manager, association + "/units", "YEAR-02");
        var unitPath = association + $"/units/{unit.Id}";
        var report = unitPath + "/statement/year-end.csv";
        using var grant = await PostAsync(manager, unitPath + "/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        grant.EnsureSuccessStatusCode();

        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var lastYear = new DateOnly(today.Year - 1, 12, 31);
        using var upload = await UploadWorkbookAsync(manager, association + $"/imports?asOf={lastYear:yyyy-MM-dd}", Workbook((unit.Code, "20.00")));
        upload.EnsureSuccessStatusCode();
        var opening = Assert.Single((await treasurer.GetFromJsonAsync<AdministrationPage<OpeningBalanceItem>>(association + "/opening-balances"))!.Items);
        using var approved = await PostAsync(treasurer, association + $"/opening-balances/{opening.Id}/sign-off", new OpeningBalanceDecision(true, null));
        approved.EnsureSuccessStatusCode();
        var payment = new PostOfficePaymentRequest(Guid.NewGuid(), 550, "Cash", "918273");
        using var paid = await PostAsync(treasurer, unitPath + "/payments", payment);
        paid.EnsureSuccessStatusCode();
        using var corrected = await PostAsync(treasurer, unitPath + $"/payments/{payment.RequestId}/reverse",
            new ReverseOfficePaymentRequest("Synthetic correction"));
        corrected.EnsureSuccessStatusCode();

        using var historic = await resident.GetAsync(report + "?year=" + lastYear.Year);
        historic.EnsureSuccessStatusCode();
        var history = await historic.Content.ReadAsStringAsync();
        Assert.Contains($"Period through (PH),{lastYear:yyyy-MM-dd}\r\n", history);
        Assert.Contains("Balance brought forward (PHP),0.00\r\n", history);
        Assert.Contains("Opening balance effective in period (PHP),20.00\r\n", history);
        Assert.Contains("Payments received (PHP),0.00\r\n", history);
        Assert.Contains("Closing balance (PHP),20.00\r\n", history);

        using var current = await resident.GetAsync(report);
        current.EnsureSuccessStatusCode();
        Assert.True(current.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", Assert.Single(current.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("text/csv", current.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"year-end-statement-{today.Year}.csv", current.Content.Headers.ContentDisposition?.FileNameStar);
        var csv = await current.Content.ReadAsStringAsync();
        Assert.Contains("Unit,\"YEAR-01\"\r\n", csv);
        Assert.Contains($"Period through (PH),{today:yyyy-MM-dd}\r\n", csv);
        Assert.Contains("Balance brought forward (PHP),20.00\r\n", csv);
        Assert.Contains("Opening balance effective in period (PHP),0.00\r\n", csv);
        Assert.Contains("Payments received (PHP),-5.50\r\n", csv);
        Assert.Contains("Payment reversals and corrections (PHP),5.50\r\n", csv);
        var statement = (await resident.GetFromJsonAsync<UnitStatement>(unitPath + "/statement"))!;
        Assert.Contains(FormattableString.Invariant($"Closing balance (PHP),{statement.BalanceCentavos / 100m:F2}\r\n"), csv);
        Assert.DoesNotContain("918273", csv);
        Assert.DoesNotContain("Synthetic correction", csv);

        using var otherUnit = await resident.GetAsync(association + $"/units/{other.Id}/statement/year-end.csv");
        Assert.Equal(HttpStatusCode.NotFound, otherUnit.StatusCode);
        using var staff = await treasurer.GetAsync(report);
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        using var nextYear = await resident.GetAsync(report + "?year=" + (today.Year + 1));
        Assert.Equal(HttpStatusCode.BadRequest, nextYear.StatusCode);
    }

    [Fact]
    public async Task BillToTenantBillingRequiresTheLinkedGrantAndStaysWithinTheLease()
    {
        var sms = new CaptureSms();
        app.SmsTransport = sms;
        var localDate = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        app.Clock.Now = new DateTimeOffset(localDate.ToDateTime(new TimeOnly(23, 58)), TimeSpan.FromHours(8)).ToUniversalTime();
        var leaseStart = localDate.AddDays(1);
        var leaseEnd = leaseStart.AddDays(1);
        var admin = await AdministratorAsync();
        using var manager = admin.Client;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(manager, association + "/units", "LEASE-1");
        var other = await CreateUnitAsync(manager, association + "/units", "LEASE-2");
        var unitPath = association + $"/units/{unit.Id}";
        var statement = unitPath + "/statement";
        var transparency = association + "/transparency/summary";
        var transparencySetting = association + "/settings/" + SettingCatalog.TenantTransparency;
        var resident = await CreateUserAsync();
        await GrantAsync(resident, AssociationRole.Resident, admin.Tenant);
        using var browser = app.Browser();
        using var login = await LoginAsync(browser, resident);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var grantRequest = new CreateUnitGrantRequest(resident.Id, "Resident", app.Clock.Now.AddDays(4));
        using var grantResponse = await PostAsync(manager, unitPath + "/grants", grantRequest);
        var grant = (await grantResponse.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        using var otherGrantResponse = await PostAsync(manager, association + $"/units/{other.Id}/grants", grantRequest);
        var otherGrant = (await otherGrantResponse.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        using var occupantResponse = await PostAsync(manager, unitPath + "/occupancies",
            new CreateOccupancyRequest("Tenant", leaseStart, leaseEnd, "Synthetic renter", "Individual", null));
        var occupant = (await occupantResponse.Content.ReadFromJsonAsync<UnitOccupancyItem>())!;
        var linkPath = unitPath + $"/occupancies/{occupant.Id}/resident-access";
        using var linkWrongUnit = await PostAsync(manager, linkPath, new LinkResidentGrantRequest(otherGrant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, linkWrongUnit.StatusCode);
        using var linked = await PostAsync(manager, linkPath, new LinkResidentGrantRequest(grant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, linked.StatusCode);
        using var before = await browser.GetAsync(statement);
        Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);
        var residentProfile = association + "/resident-profile";
        var homeUnits = association + "/units/resident-home";
        var homePath = unitPath + "/resident-home";
        Assert.Empty((await browser.GetFromJsonAsync<ResidentProfile>(residentProfile))!.UnitCodes);
        Assert.Empty((await browser.GetFromJsonAsync<AdministrationPage<UnitItem>>(homeUnits))!.Items);
        using var firstOptIn = await PostAsync(manager, transparencySetting,
            new { value = true, reason = "policy_change" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, firstOptIn.StatusCode);
        using var beforeLease = await browser.GetAsync(transparency);
        Assert.Equal(HttpStatusCode.Forbidden, beforeLease.StatusCode);
        using var announcementsBeforeLease = await browser.GetAsync(association + "/announcements");
        Assert.Equal(HttpStatusCode.Forbidden, announcementsBeforeLease.StatusCode);
        var oldPayment = new PostOfficePaymentRequest(Guid.NewGuid(), 800, "Cash", null);
        using var paidBefore = await PostAsync(treasurer, unitPath + "/payments", oldPayment);
        Assert.Equal(HttpStatusCode.OK, paidBefore.StatusCode);

        app.Clock.Now = app.Clock.Now.AddMinutes(2);
        Assert.Equal(["LEASE-1"], (await browser.GetFromJsonAsync<ResidentProfile>(residentProfile))!.UnitCodes);
        var transparencyOnly = (await browser.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(transparencyOnly.CanReadTransparency);
        Assert.False(transparencyOnly.CanReadUnitStatements);
        using var optOut = await PostAsync(manager, transparencySetting,
            new { value = false, reason = "policy_change" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, optOut.StatusCode);
        using var optedOut = await browser.GetAsync(transparency);
        Assert.Equal(HttpStatusCode.Forbidden, optedOut.StatusCode);
        using var optedOutDocuments = await browser.GetAsync(association + "/transparency/documents");
        Assert.Equal(HttpStatusCode.Forbidden, optedOutDocuments.StatusCode);
        var announcementsOnly = (await browser.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(announcementsOnly.CanReadAnnouncements);
        Assert.False(announcementsOnly.CanReadUnitStatements || announcementsOnly.CanReadTransparency);
        Assert.Empty((await browser.GetFromJsonAsync<AnnouncementPage>(association + "/announcements"))!.Items);
        using var designated = await PostAsync(manager, unitPath + "/bill-to", new SetUnitBillToRequest(occupant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, designated.StatusCode);
        var workspace = (await browser.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(workspace.CanReadUnitStatements);
        Assert.False(workspace.CanReadTransparency);
        Assert.False(workspace.CanPostOfficePayments);
        var units = (await browser.GetFromJsonAsync<AdministrationPage<UnitItem>>(association + "/units/statements"))!;
        Assert.Equal(unit.Id, Assert.Single(units.Items).Id);
        using var wrongStatement = await browser.GetAsync(association + $"/units/{other.Id}/statement");
        Assert.Equal(HttpStatusCode.NotFound, wrongStatement.StatusCode);
        using var oldStatement = await browser.GetAsync(statement + $"?asOf={localDate:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, oldStatement.StatusCode);
        using var future = await browser.GetAsync(statement + $"?asOf={leaseEnd:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        using var oldOffset = await PostAsync(treasurer, unitPath + $"/payments/{oldPayment.RequestId}/reverse",
            new ReverseOfficePaymentRequest("Pre-lease correction"));
        Assert.Equal(HttpStatusCode.OK, oldOffset.StatusCode);
        var lease = (await browser.GetFromJsonAsync<UnitStatement>(statement))!;
        Assert.Equal(leaseStart, lease.LeaseStartsOn);
        Assert.Equal(leaseEnd, lease.LeaseEndsOn);
        Assert.Null(lease.Opening);
        Assert.Empty(lease.Charges.Items);
        Assert.Equal(0, lease.BalanceCentavos);
        Assert.True(lease.CanSubmitBankDeposit);
        var proof = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVTsAAAAASUVORK5CYII=");
        var submission = new SubmitBankDepositRequest(Guid.NewGuid(), 450, "BPI", "LEASE-REF", proof);
        var depositPath = unitPath + "/bank-deposits";
        using var submitted = await PostAsync(browser, depositPath, submission);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var slips = (await browser.GetFromJsonAsync<AdministrationPage<BankDepositItem>>(depositPath))!;
        Assert.Equal(submission.RequestId, Assert.Single(slips.Items).Id);

        var billing = association + "/billing";
        using var proposed = await PostAsync(treasurer, billing + "/rates",
            new ProposeBillingRateRequest("Unit", "Flat", null, 900, leaseStart));
        var rate = (await proposed.Content.ReadFromJsonAsync<BillingRateItem>())!;
        var csrf = await manager.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        using var approval = new HttpRequestMessage(HttpMethod.Post, billing + $"/rates/{rate.Id}/approve")
        {
            Content = new ByteArrayContent("%PDF-1.4\n% resolution\n%%EOF\n"u8.ToArray())
        };
        approval.Content.Headers.ContentType = new("application/pdf");
        approval.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        using var rateApproved = await manager.SendAsync(approval);
        Assert.Equal(HttpStatusCode.OK, rateApproved.StatusCode);
        var review = (await treasurer.GetFromJsonAsync<BillingRunReview>(billing + $"/runs/review?dueOn={leaseStart:yyyy-MM-dd}"))!;
        using var posted = await PostAsync(treasurer, billing + "/runs", new PostBillingRunRequest(leaseStart, review.ReviewHash!));
        var billingRun = (await posted.Content.ReadFromJsonAsync<BillingRunItem>())!;
        using var secondOptIn = await PostAsync(manager, transparencySetting,
            new { value = true, reason = "policy_change" }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Created, secondOptIn.StatusCode);
        using var removedLink = await PostAsync(manager, linkPath, new LinkResidentGrantRequest(null), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, removedLink.StatusCode);
        Assert.Empty((await browser.GetFromJsonAsync<ResidentProfile>(residentProfile))!.UnitCodes);
        using var unlinkedTransparency = await browser.GetAsync(transparency);
        Assert.Equal(HttpStatusCode.Forbidden, unlinkedTransparency.StatusCode);
        var deliveryPath = billing + $"/runs/{billingRun.Id}/deliver-statements";
        using var noRecipients = await PostAsync(treasurer, deliveryPath, new { });
        Assert.Equal(new StatementDeliveryReceipt(0, 0, 2), await noRecipients.Content.ReadFromJsonAsync<StatementDeliveryReceipt>());
        using var restoredLink = await PostAsync(manager, linkPath, new LinkResidentGrantRequest(grant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, restoredLink.StatusCode);
        using var delivered = await PostAsync(treasurer, deliveryPath, new { });
        Assert.Equal(new StatementDeliveryReceipt(1, 0, 1), await delivered.Content.ReadFromJsonAsync<StatementDeliveryReceipt>());
        var inboxPath = association + "/units/statement-deliveries";
        var notice = Assert.Single((await browser.GetFromJsonAsync<ReceivedStatement[]>(inboxPath))!);
        Assert.Equal(unit.Id, notice.UnitId);
        Assert.Equal(leaseStart, notice.DueOn);
        var mobilePath = association + "/resident-profile/mobile";
        using var requestedMobile = await PostAsync(browser, mobilePath + "/verify", new { number = "09180005726" });
        requestedMobile.EnsureSuccessStatusCode();
        using var confirmedMobile = await PostAsync(browser, mobilePath + "/confirm", new { code = sms.Code });
        confirmedMobile.EnsureSuccessStatusCode();
        using var optedInSms = await PostAsync(browser, mobilePath + "/statement-sms", new { enabled = true }, HttpMethod.Put);
        optedInSms.EnsureSuccessStatusCode();
        var leaseCharges = (await browser.GetFromJsonAsync<UnitStatement>(statement))!.Charges.Items;
        var leaseCharge = Assert.Single(leaseCharges, item => item.CanDispute);
        var disputePath = statement + $"/charges/{leaseCharge.Id}/dispute";
        var dispute = new FileChargeDisputeRequest("Please review the lease-period due.");
        using var filed = await PostAsync(browser, disputePath, dispute);
        Assert.Equal(HttpStatusCode.NoContent, filed.StatusCode);
        Assert.Equal(unit.Id, Assert.Single((await browser.GetFromJsonAsync<AdministrationPage<UnitItem>>(homeUnits))!.Items).Id);
        var leaseHome = (await browser.GetFromJsonAsync<ResidentHomeBalance>(homePath))!;
        Assert.Equal(leaseStart, leaseHome.LeaseStartsOn);
        Assert.Equal(900, leaseHome.BalanceCentavos);
        Assert.Equal(1, leaseHome.OpenDisputes);
        var yearEnd = unitPath + "/statement/year-end.csv";
        var leaseSummary = await browser.GetStringAsync(yearEnd + "?year=" + leaseStart.Year);
        Assert.Contains($"Period start (PH),{leaseStart:yyyy-MM-dd}\r\n", leaseSummary);
        Assert.Contains("Balance brought forward (PHP),0.00\r\n", leaseSummary);
        Assert.Contains("Payments received (PHP),0.00\r\n", leaseSummary);
        Assert.Contains("Closing balance (PHP),9.00\r\n", leaseSummary);
        using var unrelatedYear = await browser.GetAsync(yearEnd + "?year=" + (leaseStart.Year - 1));
        Assert.Equal(HttpStatusCode.BadRequest, unrelatedYear.StatusCode);
        using var fallback = await PostAsync(manager, unitPath + "/bill-to", new SetUnitBillToRequest(null), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, fallback.StatusCode);
        using var afterFallback = await browser.GetAsync(statement);
        Assert.Equal(HttpStatusCode.NotFound, afterFallback.StatusCode);
        var smsPath = billing + $"/runs/{billingRun.Id}/sms-statements";
        using var unavailableSms = await PostAsync(treasurer, smsPath, new { });
        Assert.Equal(new StatementSmsReceipt(0, 0, 0, 0, 0), await unavailableSms.Content.ReadFromJsonAsync<StatementSmsReceipt>());
        Assert.Empty(sms.Alerts);
        var announcements = association + "/announcements";
        var emergency = new PublishAnnouncement(Guid.NewGuid(), "Synthetic lease notice", "Private resident instructions", true, true);
        using var publishedEmergency = await PostAsync(treasurer, announcements, emergency);
        publishedEmergency.EnsureSuccessStatusCode();
        using var emergencySms = await PostAsync(treasurer, announcements + $"/{emergency.Id}/sms", new { });
        Assert.Equal(new AnnouncementSmsReceipt(1, 0, 0, 0, 0), await emergencySms.Content.ReadFromJsonAsync<AnnouncementSmsReceipt>());
        Assert.Equal("+639180005726", Assert.Single(sms.Alerts).Number);
        var summary = (await browser.GetFromJsonAsync<TransparencySummary>(transparency))!;
        Assert.Equal(leaseStart, summary.AsOf);
        Assert.Equal(2, summary.AssessedUnits);
        Assert.Equal(0, summary.FullyPaidUnits);
        Assert.Equal(1800, summary.ReceivablesCentavos);
        Assert.Empty(summary.Expenses);
        Assert.Empty((await browser.GetFromJsonAsync<TransparencyDocumentPage>(association + "/transparency/documents"))!.Items);
        using var revokedDispute = await PostAsync(browser, disputePath, dispute);
        Assert.Equal(HttpStatusCode.Forbidden, revokedDispute.StatusCode);
        Assert.Empty((await browser.GetFromJsonAsync<ReceivedStatement[]>(inboxPath))!);
        using var removedDeposits = await browser.GetAsync(depositPath);
        Assert.Equal(HttpStatusCode.Forbidden, removedDeposits.StatusCode);
        using var restored = await PostAsync(manager, unitPath + "/bill-to", new SetUnitBillToRequest(occupant.Id), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);
        using var leaseSms = await PostAsync(treasurer, smsPath, new { });
        Assert.Equal(new StatementSmsReceipt(1, 0, 0, 0, 0), await leaseSms.Content.ReadFromJsonAsync<StatementSmsReceipt>());
        Assert.Equal(2, sms.Alerts.Count);
        Assert.All(sms.Alerts, alert => Assert.Equal("+639180005726", alert.Number));

        app.Clock.Now = new DateTimeOffset(leaseEnd.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        using var atExpiry = app.Browser();
        using var freshLogin = await LoginAsync(atExpiry, resident);
        Assert.Equal(HttpStatusCode.NoContent, freshLogin.StatusCode);
        using var expiredTransparency = await atExpiry.GetAsync(transparency);
        Assert.Equal(HttpStatusCode.Forbidden, expiredTransparency.StatusCode);
        using var expiredDocuments = await atExpiry.GetAsync(association + "/transparency/documents");
        Assert.Equal(HttpStatusCode.Forbidden, expiredDocuments.StatusCode);
        using var expiredAnnouncements = await atExpiry.GetAsync(association + "/announcements");
        Assert.Equal(HttpStatusCode.Forbidden, expiredAnnouncements.StatusCode);
        using var ordinaryAccess = await atExpiry.GetAsync(unitPath);
        Assert.Equal(HttpStatusCode.OK, ordinaryAccess.StatusCode);
        using var expiredStatement = await atExpiry.GetAsync(statement + $"?asOf={leaseStart:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.NotFound, expiredStatement.StatusCode);
        using var expiredHome = await atExpiry.GetAsync(homePath);
        Assert.Equal(HttpStatusCode.NotFound, expiredHome.StatusCode);
        using var expiredYearEnd = await atExpiry.GetAsync(yearEnd + "?year=" + leaseStart.Year);
        Assert.Equal(HttpStatusCode.NotFound, expiredYearEnd.StatusCode);
        Assert.Empty((await atExpiry.GetFromJsonAsync<AdministrationPage<UnitItem>>(homeUnits))!.Items);
        using var expiredSubmission = await PostAsync(atExpiry, depositPath, submission with { RequestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, expiredSubmission.StatusCode);
    }

    [Fact]
    public async Task BankDepositReviewKeepsProofPrivateAndPostsOneCreditPerVerifiedReference()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        using var reviewer = (await AdministratorAsync(AssociationRole.Treasurer, admin.Tenant)).Client;
        var association = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(administrator, association + "/units", "DEPOSIT-1");
        var other = await CreateUnitAsync(administrator, association + "/units", "DEPOSIT-2");
        var user = await CreateUserAsync();
        await GrantAsync(user, AssociationRole.Owner, admin.Tenant);
        using var owner = app.Browser();
        using var login = await LoginAsync(owner, user);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var unitPath = association + $"/units/{unit.Id}";
        using var added = await PostAsync(administrator, unitPath + "/grants", new CreateUnitGrantRequest(user.Id, "Owner", null));
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var statementPath = unitPath + "/statement";
        var ownerPath = unitPath + "/bank-deposits";
        var reviewPath = association + "/units/bank-deposits";
        var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVTsAAAAASUVORK5CYII=");
        var request = new SubmitBankDepositRequest(Guid.NewGuid(), 675, "BPI", "transfer-0001", image);
        using var wrongUnit = await PostAsync(owner, association + $"/units/{other.Id}/bank-deposits", request);
        Assert.Equal(HttpStatusCode.Forbidden, wrongUnit.StatusCode);
        using var invalidProof = await PostAsync(owner, ownerPath, request with { Proof = [1, 2, 3] });
        Assert.Equal(HttpStatusCode.BadRequest, invalidProof.StatusCode);
        using var submitted = await PostAsync(owner, ownerPath, request);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        using var replay = await PostAsync(owner, ownerPath, request);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var deposit = (await submitted.Content.ReadFromJsonAsync<BankDepositItem>())!;
        Assert.Equal("Pending", deposit.Status);
        var before = (await owner.GetFromJsonAsync<UnitStatement>(statementPath))!;
        Assert.True(before.CanSubmitBankDeposit);
        Assert.Equal(0, before.BalanceCentavos);
        var queue = (await reviewer.GetFromJsonAsync<AdministrationPage<BankDepositItem>>(reviewPath + "?pendingOnly=true"))!;
        Assert.Equal(deposit.Id, Assert.Single(queue.Items).Id);
        var proofPath = reviewPath + $"/{deposit.Id}/proof";
        using var privateProof = await owner.GetAsync(proofPath);
        Assert.Equal(HttpStatusCode.Forbidden, privateProof.StatusCode);
        using var publicProof = await reviewer.GetAsync(proofPath);
        Assert.Equal("image/png", publicProof.Content.Headers.ContentType!.MediaType);
        Assert.Equal(image, await publicProof.Content.ReadAsByteArrayAsync());

        app.Clock.Now = app.Clock.Now.AddSeconds(2);
        var approvalPath = reviewPath + $"/{deposit.Id}/decision";
        var emailPath = reviewPath + $"/{deposit.Id}/decision-email";
        var contactPath = association + "/units/billing-contact";
        var config = app.Services.GetRequiredService<IConfiguration>();
        config["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        config["InvitationEmail:Host"] = "unused.example.test";
        config["InvitationEmail:From"] = "billing@example.test";
        var transport = (CaptureMail)app.MailTransport!;
        using var pendingEmail = await PostAsync(reviewer, emailPath, new { });
        Assert.Equal(HttpStatusCode.Conflict, pendingEmail.StatusCode);
        using var challenge = await PostAsync(owner, contactPath + "/verify", new { email = "payer@example.test" });
        Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
        Assert.Equal("payer@example.test", transport.Address);
        var verificationCode = transport.Body!.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
        using var badCode = await PostAsync(owner, contactPath + "/confirm", new { code = new string('0', 32) });
        Assert.Equal(HttpStatusCode.BadRequest, badCode.StatusCode);
        var approval = new ReviewBankDepositRequest(true, null);
        using var reviewDenied = await PostAsync(owner, approvalPath, approval);
        Assert.Equal(HttpStatusCode.Forbidden, reviewDenied.StatusCode);
        var approvals = await Task.WhenAll(PostAsync(reviewer, approvalPath, approval), PostAsync(reviewer, approvalPath, approval));
        foreach (var approvalsResponse in approvals)
        {
            using var response = approvalsResponse;
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Verified", (await response.Content.ReadFromJsonAsync<BankDepositItem>())!.Status);
        }
        var replayCutoff = Uri.EscapeDataString(before.Through.ToString("O", CultureInfo.InvariantCulture));
        var historical = (await owner.GetFromJsonAsync<UnitStatement>(statementPath + $"?asOf={before.AsOf:yyyy-MM-dd}&through={replayCutoff}"))!;
        Assert.Equal(0, historical.BalanceCentavos);
        var paid = (await owner.GetFromJsonAsync<UnitStatement>(statementPath))!;
        Assert.Equal(-675, paid.BalanceCentavos);
        Assert.Equal("Bank deposit", Assert.Single(paid.Charges.Items).PaymentMethod);
        using var noEmail = await PostAsync(reviewer, emailPath, new { });
        Assert.Equal("NoRecipient", (await noEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        using var verifiedEmail = await PostAsync(owner, contactPath + "/confirm", new { code = verificationCode });
        Assert.Equal(HttpStatusCode.NoContent, verifiedEmail.StatusCode);
        using var consumedCode = await PostAsync(owner, contactPath + "/confirm", new { code = verificationCode });
        Assert.Equal(HttpStatusCode.BadRequest, consumedCode.StatusCode);
        using var forbiddenSend = await PostAsync(owner, emailPath, new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenSend.StatusCode);
        using var sentEmail = await PostAsync(reviewer, emailPath, new { });
        Assert.Equal("Submitted", (await sentEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal("payer@example.test", transport.Address);
        Assert.Contains("https://onboarding.example.test/onboarding/", transport.Body);
        Assert.DoesNotContain(request.Reference, transport.Body);
        Assert.DoesNotContain(unit.Code, transport.Body);
        using var emailReplay = await PostAsync(reviewer, emailPath, new { });
        Assert.Equal("Submitted", (await emailReplay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal(2, transport.SentCount);
        using var duplicate = await PostAsync(owner, ownerPath, request with { RequestId = Guid.NewGuid(), Reference = "TRANSFER-0001" });
        var duplicateItem = (await duplicate.Content.ReadFromJsonAsync<BankDepositItem>())!;
        var duplicatePath = reviewPath + $"/{duplicateItem.Id}/decision";
        using var duplicateApproval = await PostAsync(reviewer, duplicatePath, approval);
        Assert.Equal(HttpStatusCode.Conflict, duplicateApproval.StatusCode);
        using var invalidRejection = await PostAsync(reviewer, duplicatePath, new ReviewBankDepositRequest(false, null));
        Assert.Equal(HttpStatusCode.BadRequest, invalidRejection.StatusCode);
        using var rejection = await PostAsync(reviewer, duplicatePath, new ReviewBankDepositRequest(false, "Reference already credited"));
        Assert.Equal(HttpStatusCode.OK, rejection.StatusCode);
        var history = (await owner.GetFromJsonAsync<AdministrationPage<BankDepositItem>>(ownerPath))!;
        Assert.Equal("Reference already credited", Assert.Single(history.Items, item => item.Status == "Rejected").RejectionReason);
        Assert.Equal(-675, (await owner.GetFromJsonAsync<UnitStatement>(statementPath))!.BalanceCentavos);

        var matchPath = reviewPath + $"/{deposit.Id}/reconcile";
        var correctPath = reviewPath + $"/{deposit.Id}/correct";
        var match = new ReconcileBankDepositRequest(paid.AsOf, "line-001", request.AmountCentavos);
        using var deniedMatch = await PostAsync(owner, matchPath, match);
        Assert.Equal(HttpStatusCode.Forbidden, deniedMatch.StatusCode);
        using var wrongAmount = await PostAsync(reviewer, matchPath, match with { AmountCentavos = match.AmountCentavos + 1 });
        Assert.Equal(HttpStatusCode.BadRequest, wrongAmount.StatusCode);
        using var matched = await PostAsync(reviewer, matchPath, match);
        Assert.Equal(HttpStatusCode.OK, matched.StatusCode);
        var matchItem = (await matched.Content.ReadFromJsonAsync<BankDepositItem>())!;
        Assert.Equal("Reconciled", matchItem.Status);
        Assert.Equal("LINE-001", matchItem.StatementMatch!.StatementReference);
        using var retryMatch = await PostAsync(reviewer, matchPath, match);
        Assert.Equal(HttpStatusCode.OK, retryMatch.StatusCode);
        Assert.Equal(-675, (await owner.GetFromJsonAsync<UnitStatement>(statementPath))!.BalanceCentavos);
        var afterMatch = (await owner.GetFromJsonAsync<AdministrationPage<BankDepositItem>>(ownerPath))!;
        Assert.Null(Assert.Single(afterMatch.Items, item => item.Status == "Reconciled").StatementMatch);

        using var secondDeposit = await PostAsync(owner, ownerPath, request with { RequestId = Guid.NewGuid(), Reference = "TRANSFER-0002" });
        var second = (await secondDeposit.Content.ReadFromJsonAsync<BankDepositItem>())!;
        using var secondApproval = await PostAsync(reviewer, reviewPath + $"/{second.Id}/decision", approval);
        Assert.Equal(HttpStatusCode.OK, secondApproval.StatusCode);
        var secondMatchPath = reviewPath + $"/{second.Id}/reconcile";
        using var duplicateMatch = await PostAsync(reviewer, secondMatchPath, match);
        Assert.Equal(HttpStatusCode.Conflict, duplicateMatch.StatusCode);
        using var blankCorrection = await PostAsync(reviewer, correctPath, new CorrectBankDepositRequest(" "));
        Assert.Equal(HttpStatusCode.BadRequest, blankCorrection.StatusCode);
        var correctionTime = app.Clock.Now;
        app.Clock.Now = correctionTime.AddSeconds(1);
        var correction = new CorrectBankDepositRequest("Credited to the wrong unit");
        using var corrected = await PostAsync(reviewer, correctPath, correction);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        var correctedItem = (await corrected.Content.ReadFromJsonAsync<BankDepositItem>())!;
        Assert.Equal("Corrected", correctedItem.Status);
        Assert.Equal("LINE-001", correctedItem.StatementMatch!.StatementReference);
        using var retryCorrection = await PostAsync(reviewer, correctPath, correction);
        Assert.Equal(HttpStatusCode.OK, retryCorrection.StatusCode);
        using var differentCorrection = await PostAsync(reviewer, correctPath, new CorrectBankDepositRequest("Different reason"));
        Assert.Equal(HttpStatusCode.Conflict, differentCorrection.StatusCode);
        var beforeCorrection = (await owner.GetFromJsonAsync<UnitStatement>(statementPath +
            $"?asOf={paid.AsOf:yyyy-MM-dd}&through={Uri.EscapeDataString(correctionTime.ToString("O"))}"))!;
        Assert.Equal(-1350, beforeCorrection.BalanceCentavos);
        var updated = (await owner.GetFromJsonAsync<UnitStatement>(statementPath))!;
        Assert.Equal(-675, updated.BalanceCentavos);
        var dashboardPath = association + "/finance-dashboard";
        using var ownerDashboard = await owner.GetAsync(dashboardPath);
        Assert.Equal(HttpStatusCode.Forbidden, ownerDashboard.StatusCode);
        var dashboard = (await reviewer.GetFromJsonAsync<FinanceDashboard>(dashboardPath))!;
        Assert.Equal(675, dashboard.Collections[^1].AmountCentavos);
        Assert.Equal(0, dashboard.ReceivableCentavos);
        Assert.Equal(0, dashboard.AssessedUnits);
        Assert.Equal(0, dashboard.PendingDeposits);
        var exceptionPath = association + "/finance-reports/exceptions";
        using var exceptionResponse = await reviewer.GetAsync(exceptionPath + "?category=rejected-deposits");
        exceptionResponse.EnsureSuccessStatusCode();
        var rejectedException = Assert.Single((await exceptionResponse.Content.ReadFromJsonAsync<FinanceExceptionPage>())!.Items);
        Assert.Equal("deposit_rejected", rejectedException.Kind);
        Assert.Equal(unit.Code, rejectedException.UnitCode);
        Assert.Equal(request.AmountCentavos, rejectedException.AmountCentavos);
        Assert.DoesNotContain(request.Reference, await exceptionResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        var depositCorrection = Assert.Single((await reviewer.GetFromJsonAsync<FinanceExceptionPage>(exceptionPath + "?category=reversals"))!.Items);
        Assert.Equal("deposit_corrected", depositCorrection.Kind);
        Assert.Equal(-request.AmountCentavos, depositCorrection.AmountCentavos);
        Assert.Equal(675, Assert.Single(updated.Charges.Items, row => row.OriginalPaymentId == deposit.Id).AmountCentavos);
        Assert.True(Assert.Single(updated.Charges.Items, row => row.Id == deposit.Id).PaymentReversed);
        using var reusedMatch = await PostAsync(reviewer, secondMatchPath, match);
        Assert.Equal(HttpStatusCode.OK, reusedMatch.StatusCode);

        using var resubmitted = await PostAsync(owner, ownerPath, request with { RequestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.OK, resubmitted.StatusCode);
        var retryDeposit = (await resubmitted.Content.ReadFromJsonAsync<BankDepositItem>())!;
        using var approvedReplacement = await PostAsync(reviewer, reviewPath + $"/{retryDeposit.Id}/decision", approval);
        Assert.Equal(HttpStatusCode.OK, approvedReplacement.StatusCode);
        Assert.Equal(-1350, (await owner.GetFromJsonAsync<UnitStatement>(statementPath))!.BalanceCentavos);
    }

    private static async Task<HttpResponseMessage> UploadWorkbookAsync(HttpClient client, string path, byte[] workbook)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(workbook) };
        request.Content.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, ApplicationUser user)
        => PostAsync(client, "/api/v1/auth/login", new { username = user.UserName, password = Password });

    private async Task<(HttpClient Client, ApplicationUser User, Guid Tenant)> AdministratorAsync(
        AssociationRole role = AssociationRole.AssociationAdmin, Guid? tenantId = null, DateTimeOffset? endsAt = null,
        AuthApplication? host = null)
    {
        var user = await CreateUserAsync();
        var tenant = await GrantAsync(user, role, tenantId, endsAt);
        var client = (host ?? app).Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        using var setup = await PostAsync(client, "/api/v1/auth/mfa/setup", new { password = Password });
        setup.EnsureSuccessStatusCode();
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAsync(client, "/api/v1/auth/mfa/enable", new { code = Totp(key) })).StatusCode);
        return (client, user, tenant);
    }

    [Fact]
    public async Task OfficerTurnoverReviewsCancelsAndTransfersAccessAtTheTermBoundary()
    {
        var outgoing = await AdministratorAsync(endsAt: app.Clock.Now.AddMinutes(2));
        using var outgoingClient = outgoing.Client;
        var successor = await AdministratorAsync(AssociationRole.Owner, outgoing.Tenant);
        using var successorClient = successor.Client;
        var endpoint = $"/api/v1/associations/{outgoing.Tenant}/officer-turnovers";
        var settings = $"/api/v1/associations/{outgoing.Tenant}/settings";
        var request = new TurnoverRequest(outgoing.User.Id, successor.User.Id, "AssociationAdmin",
            app.Clock.Now.AddDays(25), null);
        Assert.Equal(HttpStatusCode.Forbidden, (await successorClient.GetAsync(endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(outgoingClient, endpoint, request)).StatusCode);

        var unready = await CreateUserAsync();
        await GrantAsync(unready, AssociationRole.Owner, outgoing.Tenant);
        using var unreadyPreview = await PostAsync(outgoingClient, endpoint + "/preview", request with { SuccessorUserId = unready.Id });
        Assert.Equal(HttpStatusCode.Conflict, unreadyPreview.StatusCode);
        Assert.Equal("turnover.successor_mfa_required",
            (await unreadyPreview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        using var preview = await PostAsync(outgoingClient, endpoint + "/preview", request);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var plan = (await preview.Content.ReadFromJsonAsync<TurnoverPlan>())!;
        request = request with { ExpectedEffectiveAt = plan.EffectiveAt };
        using var first = await PostAsync(outgoingClient, endpoint, request);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstItem = (await first.Content.ReadFromJsonAsync<TurnoverItem>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(outgoingClient, endpoint, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(outgoingClient, endpoint + $"/{firstItem.Id}/cancel", new { })).StatusCode);
        using var second = await PostAsync(outgoingClient, endpoint, request);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondItem = (await second.Content.ReadFromJsonAsync<TurnoverItem>())!;

        app.Clock.Now = plan.EffectiveAt.AddMicroseconds(-1);
        Assert.Equal(HttpStatusCode.OK, (await outgoingClient.GetAsync(settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await successorClient.GetAsync(settings)).StatusCode);
        app.Clock.Now = plan.EffectiveAt;
        Assert.Equal(HttpStatusCode.Forbidden, (await outgoingClient.GetAsync(settings)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await successorClient.GetAsync(settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(successorClient, endpoint + $"/{secondItem.Id}/cancel", new { })).StatusCode);
        var history = (await successorClient.GetFromJsonAsync<AdministrationPage<TurnoverItem>>(endpoint))!;
        Assert.Equal(new[] { "cancelled", "effective" }, history.Items.Select(x => x.Status));

        await using var context = database.CreateContext(outgoing.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var events = await context.AuditEvents.Where(x => x.Payload.Contains("officer_turnover.")).ToListAsync();
        Assert.Equal(3, events.Count);
        Assert.Single(events, x => x.Payload.Contains("officer_turnover.cancelled"));
    }

    private async Task<InvitationCreated> InviteAsync(HttpClient client, Guid tenant, string username,
        string role = "Owner", DateTimeOffset? expiresAt = null)
    {
        using var response = await PostAsync(client, $"/api/v1/associations/{tenant}/invitations",
            new CreateInvitationRequest(username, role, null, role == "Owner" ? null : app.Clock.Now.AddDays(7), expiresAt, "onboarding"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<InvitationCreated>())!;
    }

    private static AcceptInvitationRequest Acceptance(InvitationCreated invitation, string username)
        => new(invitation.TenantId, invitation.Id, invitation.Token, username, Password, "synthetic-v1");

    [Fact]
    public async Task AssociationHostsSelectTenantAndRejectCrossHostAccessAndEnrollment()
    {
        var owner = await CreateUserAsync();
        var first = await GrantAsync(owner, AssociationRole.Owner);
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        var invitedUsername = "synthetic-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, invitedUsername);
        await using var configured = new AuthApplication(database)
        {
            HostConfiguration = new Dictionary<string, string?>
            {
                ["AllowedHosts"] = "first.example.test;second.example.test;portal.example.test",
                ["AssociationHosts:first.example.test"] = first.ToString("D"),
                ["AssociationHosts:second.example.test"] = admin.Tenant.ToString("D")
            }
        };
        using var firstHost = configured.Browser("first.example.test");
        using var secondHost = configured.Browser("second.example.test");
        using var sharedHost = configured.Browser("portal.example.test");
        using var hostContext = await firstHost.GetAsync("/api/v1/association-context");
        Assert.True(hostContext.Headers.CacheControl?.NoStore);
        Assert.Equal(first, (await hostContext.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tenantId").GetGuid());
        using var sharedContext = await sharedHost.GetAsync("/api/v1/association-context");
        Assert.Equal(HttpStatusCode.NoContent, sharedContext.StatusCode);
        using var unknownHost = configured.Browser("unknown.example.test");
        Assert.Equal(HttpStatusCode.BadRequest, (await unknownHost.GetAsync("/api/v1/association-context")).StatusCode);

        var firstPath = $"/api/v1/associations/{first:D}";
        var secondPath = $"/api/v1/associations/{admin.Tenant:D}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await firstHost.GetAsync(firstPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(firstHost, owner)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await firstHost.GetAsync(firstPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await firstHost.GetAsync(secondPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(sharedHost, owner)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sharedHost.GetAsync(secondPath)).StatusCode);

        var acceptance = Acceptance(invitation, invitedUsername);
        using var inviteeOnFirstHost = configured.Browser("first.example.test");
        using var wrongHost = await PostAsync(inviteeOnFirstHost, "/api/v1/invitations/accept", acceptance);
        Assert.Equal(HttpStatusCode.BadRequest, wrongHost.StatusCode);
        Assert.Equal("invitation.invalid", (await wrongHost.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        using var accepted = await PostAsync(secondHost, "/api/v1/invitations/accept", acceptance);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(inviteeOnFirstHost, "/api/v1/auth/login",
            new { username = invitedUsername, password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await inviteeOnFirstHost.GetAsync(firstPath)).StatusCode);
    }

    [Fact]
    public async Task UnitGrantOpensOnlyTheAssignedUnitAndCannotReviveAfterMembershipRenewal()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var resident = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(resident, owner)).StatusCode);
        var endpoint = $"/api/v1/associations/{admin.Tenant}/units";
        var unit = await CreateUnitAsync(administrator, endpoint, " Block 1-01 ");
        var other = await CreateUnitAsync(administrator, endpoint, "Block 1-02");
        Assert.Equal("BLOCK 1-01", unit.Code);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(administrator, endpoint, new { code = "block 1-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(endpoint + $"/{unit.Id}")).StatusCode);
        var grants = endpoint + $"/{unit.Id}/grants";
        var request = new CreateUnitGrantRequest(owner.Id, "Owner", null);
        using var created = await PostAsync(administrator, grants, request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(administrator, grants, request)).StatusCode);
        var owned = (await resident.GetFromJsonAsync<AdministrationPage<UnitItem>>(endpoint))!;
        Assert.Equal(unit.Id, Assert.Single(owned.Items).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(endpoint + $"/{other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.GetAsync(grants)).StatusCode);

        var revoke = $"/api/v1/associations/{admin.Tenant}/memberships/{owner.Id}/Owner/revoke";
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(administrator, revoke, new { reason = "access_revoked" })).StatusCode);
        var invitation = await InviteAsync(administrator, admin.Tenant, owner.UserName!);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(resident, "/api/v1/invitations/accept",
            Acceptance(invitation, owner.UserName!))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await resident.GetAsync(endpoint + $"/{unit.Id}")).StatusCode);
        var history = (await administrator.GetFromJsonAsync<AdministrationPage<UnitGrantItem>>(grants))!;
        Assert.NotNull(Assert.Single(history.Items).RevokedAt);

        await using var outsider = database.CreateContext(Guid.NewGuid());
        await using var transaction = await outsider.Database.BeginTransactionAsync();
        Assert.False(await outsider.Units.IgnoreQueryFilters().AnyAsync());
        Assert.False(await outsider.UnitGrants.IgnoreQueryFilters().AnyAsync());
    }

    [Fact]
    public async Task RepresentativeCanEnrollAndReadOnlyTheGrantedUnitUntilExpiry()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var representative = await CreateUserAsync();
        var invitation = await InviteAsync(administrator, admin.Tenant, representative.UserName!, "AuthorizedRepresentative");
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, representative)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, "/api/v1/invitations/accept",
            Acceptance(invitation, representative.UserName!))).StatusCode);
        var tenantBase = $"/api/v1/associations/{admin.Tenant}";
        var unit = await CreateUnitAsync(administrator, tenantBase + "/units", "A-7");
        var url = $"{tenantBase}/units/{unit.Id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await recipient.GetAsync(tenantBase)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(administrator, url + "/grants",
            new CreateUnitGrantRequest(representative.Id, "AuthorizedRepresentative", null))).StatusCode);
        var endsAt = app.Clock.Now.AddMinutes(3);
        var request = new CreateUnitGrantRequest(representative.Id, "AuthorizedRepresentative", endsAt);
        using var created = await PostAsync(administrator, url + "/grants", request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var grant = (await created.Content.ReadFromJsonAsync<UnitGrantItem>())!;
        Assert.Equal(HttpStatusCode.OK, (await recipient.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(administrator, url + $"/grants/{grant.Id}/revoke", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await recipient.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(administrator, url + "/grants", request)).StatusCode);
        app.Clock.Now = endsAt;
        Assert.Equal(HttpStatusCode.NotFound, (await recipient.GetAsync(url)).StatusCode);

        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var records = await context.AuditEvents.Where(x => x.Payload.Contains("unit_grant.")).ToListAsync();
        Assert.Equal(3, records.Count);
        Assert.Single(records, x => x.Payload.Contains("unit_grant.revoked"));
    }

    [Fact]
    public async Task DeveloperHandoverExportsOneProjectUsingTheViewersSectionPermissions()
    {
        var developer = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var lead = developer.Client;
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var source = $"/api/v1/associations/{developer.Tenant}/developer-project";
        var project = new SaveDeveloperProject(Guid.NewGuid(), "Synthetic handover", "Liloan", "Subdivision", 10, 1, today.AddYears(1));
        var other = project with { Id = Guid.NewGuid(), Name = "Synthetic separate handover" };
        foreach (var item in new[] { project, other })
        {
            using var created = await PostAsync(lead, source, item);
            created.EnsureSuccessStatusCode();
        }
        app.Clock.Now = DateTimeOffset.UtcNow;
        var association = $"/api/v1/associations/{project.Id}";
        var otherAssociation = $"/api/v1/associations/{other.Id}";
        var path = association + "/developer-project/handover";
        var reviewer = await AdministratorAsync(AssociationRole.BoardMember, project.Id);
        using var board = reviewer.Client;
        await GrantAsync(reviewer.User, AssociationRole.AuditCommittee, project.Id);
        await GrantAsync(reviewer.User, AssociationRole.Treasurer, project.Id);

        var unit = await CreateUnitAsync(lead, association + "/units", "HANDOVER-01");
        await CreateUnitAsync(lead, otherAssociation + "/units", "OTHER-PROJECT");
        using var ownerRecord = await PostAsync(lead, association + $"/units/{unit.Id}/occupancies",
            new CreateOccupancyRequest("Owner", today, null, "Synthetic recorded owner", "Individual", null));
        ownerRecord.EnsureSuccessStatusCode();
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, project.Id);
        using var grant = await PostAsync(lead, association + $"/units/{unit.Id}/grants", new CreateUnitGrantRequest(owner.Id, "Owner", null));
        grant.EnsureSuccessStatusCode();

        var checklist = association + "/developer-project/readiness";
        using var prepared = await PostAsync(lead, checklist + "/ReconciledRecords",
            new SaveDeveloperReadiness(true, "Synthetic verified reconciliation", 0), HttpMethod.Put);
        prepared.EnsureSuccessStatusCode();
        var payment = new PostOfficePaymentRequest(Guid.NewGuid(), 42000, "Check", "PRIVATE-INVOICE");
        using var posted = await PostAsync(board, association + $"/units/{unit.Id}/payments", payment);
        posted.EnsureSuccessStatusCode();
        using var reversed = await PostAsync(board, association + $"/units/{unit.Id}/payments/{payment.RequestId}/reverse",
            new ReverseOfficePaymentRequest("Synthetic returned check"));
        reversed.EnsureSuccessStatusCode();
        var documents = association + "/transparency/documents";
        var sourcePdf = "%PDF-1.4\n% synthetic handover PDF\n%%EOF\n"u8.ToArray();
        var published = new PublishTransparencyDocument(Guid.NewGuid(), "Synthetic registration", "Other",
            sourcePdf, true);
        var withdrawn = published with { Id = Guid.NewGuid(), Title = "Withdrawn sample" };
        using var activePdf = await PostAsync(board, documents, published);
        activePdf.EnsureSuccessStatusCode();
        using var withdrawnPdf = await PostAsync(board, documents, withdrawn);
        withdrawnPdf.EnsureSuccessStatusCode();
        using var withdrawal = await PostAsync(board, documents + $"/{withdrawn.Id}/withdraw", new { });
        withdrawal.EnsureSuccessStatusCode();

        var workspace = (await board.GetFromJsonAsync<AssociationWorkspace>(association + "/workspace"))!;
        Assert.True(workspace.CanReadDeveloperHandover);
        var restricted = (await lead.GetFromJsonAsync<DeveloperHandover>(path))!;
        Assert.Equal(1, restricted.Counts.Units);
        Assert.Equal(1, restricted.Counts.OwnershipRecords);
        Assert.Equal(1, restricted.Counts.AccessAssignments);
        Assert.Null(restricted.Counts.LedgerEntries);
        Assert.Null(restricted.Counts.Documents);
        Assert.Null(restricted.Counts.AuditEvents);
        Assert.Equal(8, restricted.Counts.OpenItems);
        Assert.True(restricted.CanExport);
        using var leadResponse = await PostAsync(lead, path + "/export", new { });
        leadResponse.EnsureSuccessStatusCode();
        using (var archive = new ZipArchive(new MemoryStream(await leadResponse.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read))
        {
            Assert.Equal(new[] { "manifest.json", "ownership-register.json", "turnover-checklist.json", "unit-access.json", "units.json" },
                archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ToArray());
            using var registered = await EntryJson(archive, "units.json");
            Assert.Equal("HANDOVER-01", Assert.Single(registered.RootElement.EnumerateArray()).GetProperty("code").GetString());
        }

        var preview = (await board.GetFromJsonAsync<DeveloperHandover>(path))!;
        Assert.Equal(2, preview.Counts.LedgerEntries);
        Assert.Equal(1, preview.Counts.Documents);
        Assert.True(preview.Counts.AuditEvents > 0);
        Assert.Null(preview.Counts.AccessAssignments);
        using var export = await PostAsync(board, path + "/export", new { });
        export.EnsureSuccessStatusCode();
        Assert.True(export.Headers.CacheControl?.NoStore);
        Assert.Equal("application/zip", export.Content.Headers.ContentType?.MediaType);
        var bytes = await export.Content.ReadAsByteArrayAsync();
        using (var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            Assert.Null(archive.GetEntry("unit-access.json"));
            Assert.Null(archive.GetEntry($"documents/{withdrawn.Id:N}.pdf"));
            using var manifest = await EntryJson(archive, "manifest.json");
            var metadata = manifest.RootElement.GetProperty("snapshot");
            Assert.Equal(project.Id, metadata.GetProperty("tenantId").GetGuid());
            using var ledger = await EntryJson(archive, "unit-ledger.json");
            Assert.Equal(new long[] { -42000, 42000 }, ledger.RootElement.EnumerateArray().Select(row => row.GetProperty("amountCentavos").GetInt64()).Order().ToArray());
            Assert.DoesNotContain("PRIVATE-INVOICE", ledger.RootElement.GetRawText(), StringComparison.Ordinal);
            using var auditIndex = await EntryJson(archive, "audit-event-index.json");
            Assert.Equal(metadata.GetProperty("counts").GetProperty("auditEvents").GetInt32(), auditIndex.RootElement.GetArrayLength());
            Assert.All(auditIndex.RootElement.EnumerateArray(), row => Assert.Equal(4, row.EnumerateObject().Count()));
            var pdfName = $"documents/{published.Id:N}.pdf";
            using var pdfStream = archive.GetEntry(pdfName)!.Open();
            using var pdf = new MemoryStream();
            await pdfStream.CopyToAsync(pdf);
            Assert.Equal(sourcePdf, pdf.ToArray());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(sourcePdf)),
                manifest.RootElement.GetProperty("sha256ByFile").GetProperty(pdfName).GetString());
        }
        using var outside = await PostAsync(board, otherAssociation + "/developer-project/handover/export", new { });
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);

        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        await using (var scope = database.CreateContext(project.Id))
        await using (var transaction = await scope.Database.BeginTransactionAsync())
        {
            var exports = await scope.AuditEvents.Where(row => row.Payload.Contains("developer_handover.exported")).ToListAsync();
            Assert.Equal(2, exports.Count);
            Assert.Contains(exports, entry => entry.Payload.Contains(digest, StringComparison.Ordinal));
            (await scope.Memberships.SingleAsync(member => member.UserId == developer.User.Id)).Revoke();
            await scope.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        using var revoked = await PostAsync(lead, path + "/export", new { });
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);

        static async Task<JsonDocument> EntryJson(ZipArchive archive, string name)
        {
            using var entry = archive.GetEntry(name)!.Open();
            return await JsonDocument.ParseAsync(entry);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeveloperHandoverRequiresTwoVerifiedSignaturesAndTheApprovedDate(bool futureDate)
    {
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var approvedOn = futureDate ? today.AddDays(1) : today;
        var approvedBoundary = new DateTimeOffset(approvedOn.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        if (futureDate && app.Clock.Now < approvedBoundary.AddMinutes(-5)) { app.Clock.Now = approvedBoundary.AddMinutes(-5); }
        var developer = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var lead = developer.Client;
        var source = $"/api/v1/associations/{developer.Tenant}/developer-project";
        var project = new SaveDeveloperProject(Guid.NewGuid(), "Synthetic signed handover", "Liloan",
            futureDate ? "Subdivision" : "Condominium", 10, 1, today.AddDays(90));
        var other = project with { Id = Guid.NewGuid(), Name = "Synthetic retained project" };
        foreach (var item in new[] { project, other })
        {
            using var created = await PostAsync(lead, source, item);
            created.EnsureSuccessStatusCode();
        }
        var clockStart = futureDate ? app.Clock.Now : DateTimeOffset.UtcNow;
        app.Clock.Now = clockStart.AddTicks(-(clockStart.Ticks % 10));
        await using var boardApp = new AuthApplication(database);
        boardApp.Clock.Now = app.Clock.Now;
        var adminUser = await AdministratorAsync(AssociationRole.AssociationAdmin, project.Id);
        var presidentUser = await AdministratorAsync(AssociationRole.BoardMember, project.Id, host: boardApp);
        var treasuryUser = await AdministratorAsync(AssociationRole.Treasurer, project.Id, host: boardApp);
        var staffUser = await AdministratorAsync(AssociationRole.DeveloperAccounting, project.Id);
        using var admin = adminUser.Client;
        using var president = presidentUser.Client;
        using var treasury = treasuryUser.Client;
        using var staff = staffUser.Client;
        await GrantAsync(staffUser.User, AssociationRole.DeveloperAccounting, other.Id);

        var association = $"/api/v1/associations/{project.Id}";
        var otherProject = $"/api/v1/associations/{other.Id}/developer-project";
        var developerProject = association + "/developer-project";
        var handover = developerProject + "/handover";
        var reviews = handover + "/reviews";
        var unit = await CreateUnitAsync(lead, association + "/units", "TURN-01");
        using var unitsBeforeCutoff = await lead.GetAsync(association + "/units");
        unitsBeforeCutoff.EnsureSuccessStatusCode();
        using var sold = await PostAsync(lead, developerProject + $"/inventory/{unit.Id}",
            new DeveloperInventoryChange(today, today), HttpMethod.Put);
        sold.EnsureSuccessStatusCode();

        var first = Guid.NewGuid();
        await Pin(first);
        var certification = new CertifyDeveloperHandover(presidentUser.User.Id, treasuryUser.User.Id, "Synthetic board resolution 42", approvedOn);
        using var incomplete = await PostAsync(admin, reviews + $"/{first}/certification", certification, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, incomplete.StatusCode);

        var requirements = Enum.GetValues<ReadinessRequirement>().Where(item => item != ReadinessRequirement.UnsoldDues);
        foreach (var requirement in requirements)
        {
            using var saved = await PostAsync(lead, developerProject + "/readiness/" + requirement,
                new SaveDeveloperReadiness(true, "Synthetic certified record", 0), HttpMethod.Put);
            saved.EnsureSuccessStatusCode();
        }
        var reviewId = Guid.NewGuid();
        await Pin(reviewId);
        await Pin(reviewId);
        var review = (await admin.GetFromJsonAsync<DeveloperHandoverReviewPage>(reviews))!.Items.First();
        Assert.Equal(reviewId, review.Id);
        Assert.Equal(100, review.Readiness);
        using var unverified = await PostAsync(president, reviews + $"/{reviewId}/certification", certification, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Forbidden, unverified.StatusCode);
        using var stale = await PostAsync(admin, reviews + $"/{first}/certification", certification, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var invalid = await PostAsync(admin, reviews + $"/{reviewId}/certification",
            certification with { PresidentId = staffUser.User.Id }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
        using var certified = await PostAsync(admin, reviews + $"/{reviewId}/certification", certification, HttpMethod.Put);
        certified.EnsureSuccessStatusCode();

        using var presidentFile = await PostAsync(president, reviews + $"/{reviewId}/download", new { });
        using var treasuryFile = await PostAsync(treasury, reviews + $"/{reviewId}/download", new { });
        presidentFile.EnsureSuccessStatusCode();
        treasuryFile.EnsureSuccessStatusCode();
        var archive = await presidentFile.Content.ReadAsByteArrayAsync();
        Assert.Equal(archive, await treasuryFile.Content.ReadAsByteArrayAsync());
        Assert.Equal(review.ArchiveSha256, Convert.ToHexStringLower(SHA256.HashData(archive)));
        using var adminFile = await PostAsync(admin, reviews + $"/{reviewId}/download", new { });
        Assert.Equal(HttpStatusCode.Forbidden, adminFile.StatusCode);

        var confirm = new SignDeveloperHandover(review.ArchiveSha256);
        using var badDigest = await PostAsync(president, reviews + $"/{reviewId}/sign", new SignDeveloperHandover("different"));
        Assert.Equal(HttpStatusCode.Conflict, badDigest.StatusCode);
        using var wrongAccount = await PostAsync(admin, reviews + $"/{reviewId}/sign", confirm);
        Assert.Equal(HttpStatusCode.Forbidden, wrongAccount.StatusCode);
        using var firstSigned = await PostAsync(president, reviews + $"/{reviewId}/sign", confirm);
        firstSigned.EnsureSuccessStatusCode();
        Assert.Null((await treasury.GetFromJsonAsync<DeveloperHandoverReviewPage>(reviews))!.Items.First().CutoffAt);
        Assert.NotNull(await staff.GetFromJsonAsync<DeveloperProjectItem>(developerProject));
        using var reopened = await PostAsync(lead, developerProject + "/readiness/Banking",
            new SaveDeveloperReadiness(false, null, 1), HttpMethod.Put);
        reopened.EnsureSuccessStatusCode();
        using var incompleteSign = await PostAsync(treasury, reviews + $"/{reviewId}/sign", confirm);
        Assert.Equal(HttpStatusCode.Conflict, incompleteSign.StatusCode);
        using var closed = await PostAsync(lead, developerProject + "/readiness/Banking",
            new SaveDeveloperReadiness(true, "Synthetic certified record", 2), HttpMethod.Put);
        closed.EnsureSuccessStatusCode();

        using var secondSigned = await PostAsync(treasury, reviews + $"/{reviewId}/sign", confirm);
        secondSigned.EnsureSuccessStatusCode();
        using var retriedSignature = await PostAsync(treasury, reviews + $"/{reviewId}/sign", confirm);
        retriedSignature.EnsureSuccessStatusCode();
        var cutoff = futureDate ? approvedBoundary : app.Clock.Now;
        var scheduled = (await admin.GetFromJsonAsync<DeveloperHandoverReviewPage>(reviews))!.Items.First();
        Assert.Equal(cutoff, scheduled.CutoffAt);
        Assert.NotNull(scheduled.PresidentSignedAt);
        Assert.NotNull(scheduled.TreasurerSignedAt);
        if (futureDate)
        {
            app.Clock.Now = cutoff.AddMilliseconds(-1);
            Assert.NotNull(await lead.GetFromJsonAsync<DeveloperProjectItem>(developerProject));
            Assert.NotNull(await staff.GetFromJsonAsync<DeveloperProjectItem>(developerProject));
        }
        app.Clock.Now = cutoff;
        boardApp.Clock.Now = cutoff;
        using var leadDenied = await lead.GetAsync(developerProject);
        using var staffDenied = await staff.GetAsync(developerProject);
        Assert.Equal(HttpStatusCode.Forbidden, leadDenied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffDenied.StatusCode);
        using var unitsAfterCutoff = await lead.GetAsync(association + "/units");
        Assert.Equal(HttpStatusCode.Forbidden, unitsAfterCutoff.StatusCode);
        using var otherUnits = await lead.GetAsync($"/api/v1/associations/{other.Id}/units");
        otherUnits.EnsureSuccessStatusCode();
        Assert.NotNull(await lead.GetFromJsonAsync<DeveloperProjectItem>(otherProject));
        Assert.NotNull(await staff.GetFromJsonAsync<DeveloperProjectItem>(otherProject));
        Assert.Equal("TurnedOver", (await treasury.GetFromJsonAsync<DeveloperHandover>(handover))!.Stage);
        using var retained = await PostAsync(president, reviews + $"/{reviewId}/download", new { });
        retained.EnsureSuccessStatusCode();
        Assert.Equal(archive, await retained.Content.ReadAsByteArrayAsync());
        using var lateInvite = await PostAsync(admin, association + "/invitations",
            new CreateInvitationRequest("synthetic-late-developer", nameof(AssociationRole.DeveloperRepresentative), null,
                cutoff.AddDays(2), null, "onboarding"));
        Assert.Equal(HttpStatusCode.Conflict, lateInvite.StatusCode);

        await using var scope = database.CreateContext(project.Id);
        await using var transaction = await scope.Database.BeginTransactionAsync();
        Assert.Equal(2, await scope.AuditEvents.CountAsync(row => row.Payload.Contains("developer_handover.signed")));
        Assert.Single(await scope.AuditEvents.Where(row => row.Payload.Contains("developer_handover.cutoff_scheduled")).ToListAsync());

        async Task Pin(Guid id)
        {
            using var pinned = await PostAsync(president, reviews, new PinDeveloperHandover(id));
            pinned.EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task DeveloperBuyerEnrollmentGrantsOnlyTheInvitedSoldUnit()
    {
        var developer = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var lead = developer.Client;
        var source = $"/api/v1/associations/{developer.Tenant}/developer-project";
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var project = new SaveDeveloperProject(Guid.NewGuid(), "Synthetic buyer project", "Liloan", "Subdivision", 20, 1, today.AddYears(1));
        var other = project with { Id = Guid.NewGuid(), Name = "Synthetic other project" };
        foreach (var item in new[] { project, other })
        {
            using var provisioned = await PostAsync(lead, source, item);
            provisioned.EnsureSuccessStatusCode();
        }
        app.Clock.Now = DateTimeOffset.UtcNow;
        var association = $"/api/v1/associations/{project.Id}";
        var otherAssociation = $"/api/v1/associations/{other.Id}";
        var endpoint = association + "/developer-project/buyer-invitations";
        var first = await SoldUnit("BUYER-1", today);
        var second = await SoldUnit("BUYER-2", today);
        var spare = await SoldUnit("BUYER-3", today);
        var future = await SoldUnit("FUTURE-1", today.AddDays(3));
        var username = "buyer-" + Guid.NewGuid().ToString("N");
        var request = new DeveloperBuyerRequest(first, username);

        var directory = (await lead.GetFromJsonAsync<DeveloperBuyerDirectory>(endpoint))!;
        Assert.Equal(3, directory.Items.Count);
        Assert.False(directory.CanEmail);
        Assert.DoesNotContain(directory.Items, row => row.UnitId == future);
        Assert.Equal(spare, Assert.Single((await lead.GetFromJsonAsync<DeveloperBuyerDirectory>(endpoint + "?search=buyer-3"))!.Items).UnitId);
        using var unsold = await PostAsync(lead, endpoint, request with { UnitId = future });
        Assert.Equal(HttpStatusCode.BadRequest, unsold.StatusCode);
        using var crossProject = await PostAsync(lead, otherAssociation + "/developer-project/buyer-invitations", request);
        Assert.Equal(HttpStatusCode.BadRequest, crossProject.StatusCode);
        using var manager = (await AdministratorAsync(AssociationRole.PropertyManager, project.Id)).Client;
        using var unprivileged = await PostAsync(manager, endpoint, request);
        Assert.Equal(HttpStatusCode.Forbidden, unprivileged.StatusCode);

        var notice = (await lead.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        var configuration = app.Services.GetRequiredService<IConfiguration>();
        configuration["Privacy:RequireAcknowledgment"] = "true";
        using var requiresNotice = await PostAsync(lead, endpoint, request);
        Assert.Equal(HttpStatusCode.Forbidden, requiresNotice.StatusCode);
        using var acknowledged = await PostAsync(lead, association + "/privacy-notice/acknowledge", new { notice.Version, notice.Hash });
        acknowledged.EnsureSuccessStatusCode();

        var firstInvite = await Issue(first);
        var secondInvite = await Issue(second);
        Assert.NotEqual(firstInvite.Token, secondInvite.Token);
        using var competing = await PostAsync(lead, endpoint, request with { Username = "synthetic-competitor" });
        Assert.Equal(HttpStatusCode.Conflict, competing.StatusCode);
        var listed = (await lead.GetFromJsonAsync<DeveloperBuyerDirectory>(endpoint))!;
        Assert.Equal(firstInvite.Id, listed.Items.Single(unit => unit.UnitId == first).Pending!.Id);
        Assert.Equal(secondInvite.Id, listed.Items.Single(unit => unit.UnitId == second).Pending!.Id);

        await using var buyerHost = new AuthApplication(database);
        buyerHost.Services.GetRequiredService<IConfiguration>()["Privacy:RequireAcknowledgment"] = "true";
        using var buyer = buyerHost.Browser();
        var acceptance = new AcceptInvitationRequest(project.Id, firstInvite.Id, firstInvite.Token, username, Password, notice.Version);
        using var wrongScope = await PostAsync(buyer, "/api/v1/invitations/accept", acceptance with { TenantId = other.Id });
        Assert.Equal(HttpStatusCode.BadRequest, wrongScope.StatusCode);
        using var wrongRecipient = await PostAsync(buyer, "/api/v1/invitations/accept", acceptance with { Username = "wrong-buyer" });
        Assert.Equal(HttpStatusCode.BadRequest, wrongRecipient.StatusCode);
        using var accepted = await PostAsync(buyer, "/api/v1/invitations/accept", acceptance);
        accepted.EnsureSuccessStatusCode();
        using var replay = await PostAsync(buyer, "/api/v1/invitations/accept", acceptance);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var signIn = await LoginAsync(buyer, new ApplicationUser { UserName = username });
        signIn.EnsureSuccessStatusCode();
        var directoryPath = association + "/units/statements";
        Assert.Equal(first, Assert.Single((await buyer.GetFromJsonAsync<AdministrationPage<UnitItem>>(directoryPath))!.Items).Id);
        using var secondAccepted = await PostAsync(buyer, "/api/v1/invitations/accept", acceptance with
        {
            InvitationId = secondInvite.Id, Token = secondInvite.Token, Password = null
        });
        secondAccepted.EnsureSuccessStatusCode();
        var visible = (await buyer.GetFromJsonAsync<AdministrationPage<UnitItem>>(directoryPath))!.Items.Select(unit => unit.Id).ToArray();
        Assert.Equal(new[] { first, second }, visible);
        using var unrelated = await buyer.GetAsync(association + $"/units/{spare}/statement");
        Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
        using var assigned = await PostAsync(lead, endpoint, request);
        Assert.Equal(HttpStatusCode.Conflict, assigned.StatusCode);

        configuration["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        configuration["InvitationEmail:Host"] = "smtp.example.test";
        configuration["InvitationEmail:From"] = "noreply@example.test";
        var transport = (CaptureMail)app.MailTransport!;
        transport.Fail = true;
        using var email = await PostAsync(lead, endpoint, new DeveloperBuyerRequest(spare, "email-buyer", "buyer@example.test"));
        Assert.Equal(HttpStatusCode.Created, email.StatusCode);
        var fallback = await email.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("unconfirmed", fallback.GetProperty("delivery").GetString());
        var token = fallback.GetProperty("token").GetString()!;
        var emailId = fallback.GetProperty("id").GetGuid();
        Assert.Equal("buyer@example.test", transport.Address);
        Assert.Contains("BUYER-3", transport.Body, StringComparison.Ordinal);
        Assert.Contains(token, transport.Body, StringComparison.Ordinal);
        using var cancel = await PostAsync(lead, association + $"/invitations/{emailId}/revoke", new { });
        cancel.EnsureSuccessStatusCode();
        using var anonymous = buyerHost.Browser();
        using var canceled = await PostAsync(anonymous, "/api/v1/invitations/accept",
            new AcceptInvitationRequest(project.Id, emailId, token, "email-buyer", Password, notice.Version));
        Assert.Equal(HttpStatusCode.BadRequest, canceled.StatusCode);

        var replacement = await Issue(spare);
        await using (var scope = database.CreateContext(project.Id))
        await using (var transaction = await scope.Database.BeginTransactionAsync())
        {
            var audits = await scope.AuditEvents.Where(row => row.Payload.Contains("developer_buyer")).Select(row => row.Payload).ToListAsync();
            Assert.Contains(audits, row => row.Contains(spare.ToString(), StringComparison.Ordinal));
            Assert.DoesNotContain(audits, row => row.Contains(token, StringComparison.Ordinal) || row.Contains("buyer@example.test", StringComparison.Ordinal));
            (await scope.Memberships.SingleAsync(member => member.UserId == developer.User.Id)).Revoke();
            await scope.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        using var revokedIssuer = await PostAsync(buyer, "/api/v1/invitations/accept", acceptance with
        {
            InvitationId = replacement.Id, Token = replacement.Token, Password = null
        });
        Assert.Equal(HttpStatusCode.BadRequest, revokedIssuer.StatusCode);
        Assert.Equal(2, (await buyer.GetFromJsonAsync<AdministrationPage<UnitItem>>(directoryPath))!.Items.Count);

        async Task<InvitationCreated> Issue(Guid unitId)
        {
            using var response = await PostAsync(lead, endpoint, request with { UnitId = unitId });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<InvitationCreated>())!;
        }

        async Task<Guid> SoldUnit(string code, DateOnly soldOn)
        {
            var unit = await CreateUnitAsync(lead, association + "/units", code);
            using var recorded = await PostAsync(lead, association + $"/developer-project/inventory/{unit.Id}",
                new DeveloperInventoryChange(today, soldOn), HttpMethod.Put);
            recorded.EnsureSuccessStatusCode();
            return unit.Id;
        }
    }

    [Fact]
    public async Task DeveloperDuesKeepPostedChargesAndPaymentsSeparateAfterSale()
    {
        var developer = await AdministratorAsync(AssociationRole.DeveloperRepresentative);
        using var lead = developer.Client;
        var today = DateOnly.FromDateTime(app.Clock.Now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var nextMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        var sale = nextMonth.AddMonths(1);
        var project = new SaveDeveloperProject(Guid.NewGuid(), "Synthetic dues project", "Liloan", "Subdivision", 20, 1, today.AddYears(1));
        using var created = await PostAsync(lead, $"/api/v1/associations/{developer.Tenant}/developer-project", project);
        created.EnsureSuccessStatusCode();
        app.Clock.Now = DateTimeOffset.UtcNow;
        using var treasurer = (await AdministratorAsync(AssociationRole.Treasurer, project.Id)).Client;
        using var board = (await AdministratorAsync(AssociationRole.BoardMember, project.Id)).Client;
        var association = $"/api/v1/associations/{project.Id}";
        var billing = association + "/billing";
        var inventory = association + "/developer-project/inventory";
        var readiness = association + "/developer-project/readiness";
        var unit = await CreateUnitAsync(lead, association + "/units", "LOT-01");
        var unitInventory = inventory + "/" + unit.Id;
        var account = association + "/units/" + unit.Id;

        Assert.Equal(1, (await lead.GetFromJsonAsync<DeveloperInventory>(inventory))!.UnclassifiedUnits);
        var temporaryReview = await treasuryReview();
        Assert.False(Assert.Single(temporaryReview.Units).DeveloperLiable);
        using var designation = await PostAsync(lead, unitInventory, new DeveloperInventoryChange(today, null), HttpMethod.Put);
        designation.EnsureSuccessStatusCode();
        Assert.True(Assert.Single((await treasuryReview()).Units).DeveloperLiable);

        using var proposed = await PostAsync(lead, billing + "/rates", new ProposeBillingRateRequest("Unit", "Flat", null, 60000, today));
        var rate = (await proposed.Content.ReadFromJsonAsync<BillingRateItem>())!;
        using var approval = new HttpRequestMessage(HttpMethod.Post, billing + $"/rates/{rate.Id}/approve")
        {
            Content = new ByteArrayContent("%PDF-1.4\n% synthetic dues resolution\n%%EOF\n"u8.ToArray())
        };
        approval.Content.Headers.ContentType = new("application/pdf");
        var csrf = await board.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        approval.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        using var approved = await board.SendAsync(approval);
        approved.EnsureSuccessStatusCode();

        var originalRun = await PostRun(today, true);
        await PostRun(nextMonth, true);
        using var prohibitedSale = await PostAsync(lead, unitInventory, new DeveloperInventoryChange(null, today), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, prohibitedSale.StatusCode);
        using var acceptedSale = await PostAsync(lead, unitInventory, new DeveloperInventoryChange(null, sale), HttpMethod.Put);
        acceptedSale.EnsureSuccessStatusCode();
        await PostRun(sale, false);
        using var delivery = await PostAsync(treasurer, billing + $"/runs/{originalRun.Id}/deliver-statements", new { });
        Assert.Equal(new StatementDeliveryReceipt(0, 0, 0), await delivery.Content.ReadFromJsonAsync<StatementDeliveryReceipt>());

        var records = (await treasurer.GetFromJsonAsync<DeveloperInventory>(inventory + "?search=LOT"))!;
        Assert.True(records.CanPostPayment && records.CanReversePayment);
        Assert.Equal(120000, records.OutstandingCentavos);
        Assert.Equal(sale, Assert.Single(records.Units).SoldOn);
        var financePath = association + "/finance-dashboard";
        Assert.Equal(60000, (await treasurer.GetFromJsonAsync<FinanceDashboard>(financePath))!.ReceivableCentavos);
        var payment = new PostOfficePaymentRequest(Guid.NewGuid(), 90000, "Check", "OFFICE-01");
        using var payerCannotPost = await PostAsync(lead, unitInventory + "/payments", payment);
        Assert.Equal(HttpStatusCode.Forbidden, payerCannotPost.StatusCode);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var saved = await PostAsync(treasurer, unitInventory + "/payments", payment);
            saved.EnsureSuccessStatusCode();
        }
        Assert.Equal(30000, (await lead.GetFromJsonAsync<DeveloperInventory>(inventory))!.OutstandingCentavos);
        var treasury = (await treasurer.GetFromJsonAsync<FinanceDashboard>(financePath))!;
        Assert.Equal(0, treasury.ReceivableCentavos);
        Assert.Equal(90000, treasury.Collections.Single(month => month.Month.Month == today.Month && month.Month.Year == today.Year).AmountCentavos);
        using var overpayment = await PostAsync(treasurer, unitInventory + "/payments",
            payment with { RequestId = Guid.NewGuid(), AmountCentavos = 30001 });
        Assert.Equal(HttpStatusCode.Conflict, overpayment.StatusCode);
        Assert.False((await lead.GetFromJsonAsync<DeveloperReadiness>(readiness))!.Items.Single(row => row.TracksDues).Completed);

        using var finalPayment = await PostAsync(treasurer, unitInventory + "/payments",
            payment with { RequestId = Guid.NewGuid(), AmountCentavos = 30000 });
        finalPayment.EnsureSuccessStatusCode();
        Assert.True((await lead.GetFromJsonAsync<DeveloperReadiness>(readiness))!.Items.Single(row => row.TracksDues).Completed);

        var buyer = await CreateUserAsync();
        await GrantAsync(buyer, AssociationRole.Owner, project.Id);
        using var buyerBrowser = app.Browser();
        using var login = await LoginAsync(buyerBrowser, buyer);
        login.EnsureSuccessStatusCode();
        using var deniedInventory = await buyerBrowser.GetAsync(inventory);
        Assert.Equal(HttpStatusCode.Forbidden, deniedInventory.StatusCode);
        using var access = await PostAsync(lead, account + "/grants", new CreateUnitGrantRequest(buyer.Id, "Owner", null));
        access.EnsureSuccessStatusCode();
        var statement = (await buyerBrowser.GetFromJsonAsync<UnitStatement>(account + $"/statement?asOf={sale:yyyy-MM-dd}"))!;
        Assert.Equal(60000, Assert.Single(statement.Charges.Items).AmountCentavos);
        Assert.Equal(60000, statement.BalanceCentavos);

        using var reversed = await PostAsync(treasurer, unitInventory + $"/payments/{payment.RequestId}/reverse",
            new ReverseOfficePaymentRequest("Check returned"));
        reversed.EnsureSuccessStatusCode();
        Assert.False((await lead.GetFromJsonAsync<DeveloperReadiness>(readiness))!.Items.Single(row => row.TracksDues).Completed);
        Assert.Equal(90000, (await lead.GetFromJsonAsync<DeveloperInventory>(inventory))!.OutstandingCentavos);
        Assert.Equal(60000, (await treasurer.GetFromJsonAsync<FinanceDashboard>(financePath))!.ReceivableCentavos);

        await using var scope = database.CreateContext(project.Id);
        await using var transaction = await scope.Database.BeginTransactionAsync();
        var allocations = await scope.DeveloperDuesAllocations.Where(row => row.PaymentId == payment.RequestId).ToListAsync();
        Assert.Equal(new long[] { 30000, 60000 }, allocations.Select(row => row.AmountCentavos).Order().ToArray());
        Assert.Equal(2, await scope.AuditEvents.CountAsync(row => row.Payload.Contains("developer_inventory.updated")));
        Assert.Equal(3, await scope.AuditEvents.CountAsync(row => row.Payload.Contains("developer_dues.allocated")));

        async Task<BillingRunReview> treasuryReview() =>
            (await treasurer.GetFromJsonAsync<BillingRunReview>(billing + $"/runs/review?dueOn={today:yyyy-MM-dd}"))!;

        async Task<BillingRunItem> PostRun(DateOnly dueOn, bool developerLiable)
        {
            var review = (await treasurer.GetFromJsonAsync<BillingRunReview>(billing + $"/runs/review?dueOn={dueOn:yyyy-MM-dd}"))!;
            Assert.Equal(developerLiable, Assert.Single(review.Units).DeveloperLiable);
            using var posted = await PostAsync(treasurer, billing + "/runs", new PostBillingRunRequest(dueOn, Assert.IsType<string>(review.ReviewHash)));
            posted.EnsureSuccessStatusCode();
            return (await posted.Content.ReadFromJsonAsync<BillingRunItem>())!;
        }
    }

    private static async Task<UnitItem> CreateUnitAsync(HttpClient client, string endpoint, string code)
    {
        using var response = await PostAsync(client, endpoint, new { code });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UnitItem>())!;
    }

    [Fact]
    public async Task EmailDeliveryUsesConfiguredOriginAndKeepsCommittedInviteOnRelayFailure()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "mail-" + Guid.NewGuid().ToString("N");
        var endpoint = $"/api/v1/associations/{admin.Tenant}/invitations/email";
        var request = new { email = "recipient@example.test", invitation = new CreateInvitationRequest(username, "Owner", null, null, null, "onboarding") };
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(administrator, endpoint, request)).StatusCode);

        var config = app.Services.GetRequiredService<IConfiguration>();
        config["InvitationEmail:PublicOrigin"] = "https://onboarding.example.test";
        config["InvitationEmail:Host"] = "unused.example.test";
        config["InvitationEmail:From"] = "invitations@example.test";
        var transport = (CaptureMail)app.MailTransport!;
        using var issued = await PostAsync(administrator, endpoint, request);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var result = await issued.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("submitted", result.GetProperty("delivery").GetString());
        Assert.False(result.TryGetProperty("token", out _));
        Assert.Equal(request.email, transport.Address);
        var link = new Uri(transport.Body!.Split('\n').Single(line => line.StartsWith("Accept the invitation:", StringComparison.Ordinal))
            .Split(' ', 4)[3].Trim());
        Assert.Equal("onboarding.example.test", link.Host);
        Assert.Equal("/onboarding/", link.AbsolutePath);
        Assert.Empty(link.Query);
        Assert.Contains($"tenant={admin.Tenant:D}", link.Fragment);
        Assert.Contains($"invite={result.GetProperty("id").GetGuid():D}", link.Fragment);

        transport.Fail = true;
        using var retry = await PostAsync(administrator, endpoint, request);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        var fallback = await retry.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("unconfirmed", fallback.GetProperty("delivery").GetString());
        Assert.Equal(64, fallback.GetProperty("token").GetString()!.Length);
        var invitation = fallback.Deserialize<InvitationCreated>(JsonSerializerOptions.Web)!;
        using var recipient = app.Browser();
        using var accepted = await PostAsync(recipient, "/api/v1/invitations/accept?details=true", Acceptance(invitation, username));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.False((await accepted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requiresMfa").GetBoolean());
    }

    [Fact]
    public async Task OperatorCommandReissuesPendingInviteAndFirstAdminCanEnrollOnlyOnce()
    {
        var tenant = Guid.NewGuid();
        var recipient = "initial-" + Guid.NewGuid().ToString("N");
        var termEnd = DateTimeOffset.UtcNow.AddDays(7);
        var first = await BootstrapAsync(tenant, recipient, termEnd);
        Assert.Equal(0, first.ExitCode);
        var second = await BootstrapAsync(tenant, recipient, termEnd);
        Assert.Equal(0, second.ExitCode);
        var oldInvite = JsonSerializer.Deserialize<InvitationCreated>(first.Output, JsonSerializerOptions.Web)!;
        var invite = JsonSerializer.Deserialize<InvitationCreated>(second.Output, JsonSerializerOptions.Web)!;
        Assert.NotEqual(oldInvite.Id, invite.Id);

        app.Clock.Now = DateTimeOffset.UtcNow;
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostAsync(client, "/api/v1/invitations/accept", Acceptance(oldInvite, recipient))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAsync(client, "/api/v1/invitations/accept", Acceptance(invite, recipient))).StatusCode);
        var blocked = await BootstrapAsync(tenant, recipient, termEnd);
        Assert.Equal(1, blocked.ExitCode);
        Assert.Equal("association.bootstrap_unavailable", blocked.Error.Trim());
        Assert.Empty(blocked.Output);

        app.Services.GetRequiredService<IConfiguration>()["Privacy:RequireAcknowledgment"] = "true";
        using var login = await PostAsync(client, "/api/v1/auth/login", new { username = recipient, password = Password });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var membersUrl = $"/api/v1/associations/{tenant}/memberships";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(membersUrl)).StatusCode);
        using var setup = await PostAsync(client, "/api/v1/auth/mfa/setup", new { password = Password });
        setup.EnsureSuccessStatusCode();
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAsync(client, "/api/v1/auth/mfa/enable", new { code = Totp(key) })).StatusCode);
        var members = (await client.GetFromJsonAsync<AdministrationPage<MembershipItem>>(membersUrl))!;
        Assert.Equal("AssociationAdmin", Assert.Single(members.Items).Role);
        await using var scope = app.Services.CreateAsyncScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<IAuditVerifier>()
            .VerifyTenantAsync(tenant, CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task ExistingMemberMustAcknowledgeTheExactNoticeForEachAssociationAndVersion()
    {
        var user = await CreateUserAsync();
        var tenant = await GrantAsync(user, AssociationRole.Owner);
        var secondTenant = await GrantAsync(user, AssociationRole.Owner);
        var config = app.Services.GetRequiredService<IConfiguration>();
        config["Privacy:RequireAcknowledgment"] = "true";
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        var associationUrl = $"/api/v1/associations/{tenant}";
        var acknowledgeUrl = $"{associationUrl}/privacy-notice/acknowledge";
        using var blocked = await client.GetAsync(associationUrl);
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("privacy.acknowledgment_required",
            (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var first = (await client.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        var evidence = new { first.Version, first.Hash };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(acknowledgeUrl, evidence)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(client,
            $"/api/v1/associations/{Guid.NewGuid()}/privacy-notice/acknowledge", evidence)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, acknowledgeUrl,
            new { first.Version, Hash = "different" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, acknowledgeUrl, evidence)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, acknowledgeUrl, evidence)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(associationUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/associations/{secondTenant}")).StatusCode);

        config["Privacy:NoticeVersion"] = "synthetic-v2";
        config["Privacy:NoticeText"] = "Updated synthetic notice.";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(associationUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, acknowledgeUrl, evidence)).StatusCode);
        var second = (await client.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, acknowledgeUrl,
            new { second.Version, second.Hash })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(associationUrl)).StatusCode);
        config["Privacy:NoticeText"] = "";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(associationUrl)).StatusCode);

        await using var context = database.CreateContext(tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(2, await context.PrivacyAcknowledgments.CountAsync(x => x.UserId == user.Id));
        var events = await context.AuditEvents.Where(x => x.Payload.Contains("privacy.acknowledged")).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.All(events, entry =>
        {
            using var payload = JsonDocument.Parse(entry.Payload);
            Assert.Equal(user.Id, payload.RootElement.GetProperty("actorId").GetGuid());
        });
    }

    private async Task<(int ExitCode, string Output, string Error)> BootstrapAsync(
        Guid tenant, string recipient, DateTimeOffset termEnd)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { typeof(Program).Assembly.Location, "bootstrap-association", tenant.ToString(),
                     "Synthetic first association", "Hoa", recipient, termEnd.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) })
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["ConnectionStrings__Komunidad"] = database.AppConnectionString;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        start.Environment["Privacy__NoticeVersion"] = "synthetic-v1";
        start.Environment["Privacy__NoticeText"] = "Synthetic privacy notice for integration tests only.";
        start.Environment["DataProtection__KeyPath"] = Path.Combine(AppContext.BaseDirectory, "bootstrap-test-keys");
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var error = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
        }
    }

    [Fact]
    public async Task NewAccountAcceptanceIsSingleUseAcknowledgedAndAuditedWithoutSecrets()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, username))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await recipient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, username))).StatusCode);
        ApplicationUser user;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            user = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByNameAsync(username))!;
            Assert.NotNull(user);
        }
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, user)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recipient.GetAsync($"/api/v1/associations/{admin.Tenant}")).StatusCode);
        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        var stored = await context.Invitations.SingleAsync();
        Assert.Equal(user.Id, stored.AcceptedBy);
        Assert.NotEqual(invitation.Token, stored.TokenHash);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invitation.Token))), stored.TokenHash);
        Assert.DoesNotContain(username, stored.RecipientCiphertext, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("synthetic-v1", (await context.PrivacyAcknowledgments.SingleAsync()).NoticeVersion);
        var events = await context.AuditEvents.Select(x => x.Payload).ToListAsync();
        Assert.Contains(events, x => x.Contains("privacy.acknowledged", StringComparison.Ordinal));
        Assert.Contains(events, x => x.Contains("membership.insert", StringComparison.Ordinal) && x.Contains("invitation_accepted", StringComparison.Ordinal));
        Assert.Contains(events, x => x.Contains("invitation.update", StringComparison.Ordinal) && x.Contains(user.Id.ToString(), StringComparison.Ordinal));
        Assert.All(events, payload =>
        {
            Assert.DoesNotContain(invitation.Token, payload);
            Assert.DoesNotContain(stored.TokenHash, payload);
            Assert.DoesNotContain(username, payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Password, payload);
        });
    }

    [Fact]
    public async Task ExistingAccountMustSignInAsTheRecipientAndPasswordIsNotChanged()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var user = await CreateUserAsync();
        var otherUser = await CreateUserAsync();
        var invitation = await InviteAsync(administrator, admin.Tenant, user.UserName!);
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, user.UserName!))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, otherUser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, user.UserName!))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, user)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, "/api/v1/invitations/accept",
            Acceptance(invitation, user.UserName!) with { Password = "Must-not-replace-account-password!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, user)).StatusCode);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("replaced")]
    [InlineData("wrong_tenant")]
    [InlineData("wrong_recipient")]
    [InlineData("wrong_token")]
    [InlineData("wrong_notice")]
    public async Task InvalidInvitationsDoNotCreateAccounts(string failure)
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        var request = Acceptance(invitation, username);
        switch (failure)
        {
            case "expired": app.Clock.Now = invitation.ExpiresAt; break;
            case "revoked":
                Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(administrator,
                    $"/api/v1/associations/{admin.Tenant}/invitations/{invitation.Id}/revoke", new { })).StatusCode);
                break;
            case "replaced": await InviteAsync(administrator, admin.Tenant, username); break;
            case "wrong_tenant": request = request with { TenantId = Guid.NewGuid() }; break;
            case "wrong_recipient": request = request with { Username = "someone-else" }; break;
            case "wrong_token": request = request with { Token = new string('0', 64) }; break;
            case "wrong_notice": request = request with { PrivacyNoticeVersion = "outdated" }; break;
        }
        using var recipient = app.Browser();
        using var response = await PostAsync(recipient, "/api/v1/invitations/accept", request);
        Assert.Equal(failure == "wrong_notice" ? HttpStatusCode.Conflict : HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByNameAsync(username));
    }

    [Fact]
    public async Task IssuerRevocationInvalidatesOutstandingInvitation()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        await using (var context = database.CreateContext(admin.Tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            (await context.Memberships.SingleAsync()).Revoke();
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, username))).StatusCode);
    }

    [Fact]
    public async Task ConcurrentAcceptanceCreatesOneMembershipAndOneAcknowledgment()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        using var first = app.Browser();
        using var second = app.Browser();
        var responses = await Task.WhenAll(PostAsync(first, "/api/v1/invitations/accept", Acceptance(invitation, username)),
            PostAsync(second, "/api/v1/invitations/accept", Acceptance(invitation, username)));
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.BadRequest);
        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(2, await context.Memberships.CountAsync());
        Assert.Single(await context.PrivacyAcknowledgments.ToListAsync());
    }

    [Fact]
    public async Task LastAdminAndSelfChangesAreProtectedAndRevocationTakesEffectImmediately()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        using var lastAdmin = await PostAsync(administrator,
            $"/api/v1/associations/{admin.Tenant}/memberships/{admin.User.Id}/AssociationAdmin/revoke", new { reason = "officer_turnover" });
        Assert.Equal(HttpStatusCode.Conflict, lastAdmin.StatusCode);
        Assert.Equal("membership.last_admin", (await lastAdmin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, owner)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recipient.GetAsync($"/api/v1/associations/{admin.Tenant}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(administrator,
            $"/api/v1/associations/{admin.Tenant}/memberships/{owner.Id}/Owner/revoke", new { reason = "access_revoked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recipient.GetAsync($"/api/v1/associations/{admin.Tenant}")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentAdministratorsCannotRevokeEachOtherAndLeaveNoAdministrator()
    {
        var first = await AdministratorAsync();
        using var firstClient = first.Client;
        var second = await AdministratorAsync(tenantId: first.Tenant);
        using var secondClient = second.Client;
        var results = await Task.WhenAll(PostAsync(firstClient,
            $"/api/v1/associations/{first.Tenant}/memberships/{second.User.Id}/AssociationAdmin/revoke", new { reason = "officer_turnover" }),
            PostAsync(secondClient, $"/api/v1/associations/{first.Tenant}/memberships/{first.User.Id}/AssociationAdmin/revoke", new { reason = "officer_turnover" }));
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Forbidden);
        await using var context = database.CreateContext(first.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Equal(1, await context.Memberships.CountAsync(x => !x.IsRevoked));
    }

    [Fact]
    public async Task DelegationCannotEscalateRolesAndOfficersRequireTerms()
    {
        var manager = await AdministratorAsync(AssociationRole.PropertyManager);
        using var client = manager.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        foreach (var role in new[] { "AssociationAdmin", "Treasurer", "PropertyManager", "Support" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(client, $"/api/v1/associations/{manager.Tenant}/invitations",
                new CreateInvitationRequest(username, role, null, app.Clock.Now.AddDays(7), null, "onboarding"))).StatusCode);
        }
        await InviteAsync(client, manager.Tenant, username);
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(administrator, $"/api/v1/associations/{admin.Tenant}/invitations",
            new CreateInvitationRequest(username, "Treasurer", null, null, null, "onboarding"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(administrator, $"/api/v1/associations/{admin.Tenant}/invitations",
            new CreateInvitationRequest(admin.User.UserName!, "Owner", null, null, null, "onboarding"))).StatusCode);
        using var unprivileged = app.Browser();
        var owner = await CreateUserAsync();
        await GrantAsync(owner, AssociationRole.Owner, admin.Tenant);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(unprivileged, owner)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unprivileged.GetAsync($"/api/v1/associations/{admin.Tenant}/invitations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unprivileged.GetAsync($"/api/v1/associations/{admin.Tenant}/memberships")).StatusCode);
    }

    [Fact]
    public async Task NewOfficerCannotManageUntilMfaIsCompletedAndListsAreTenantScoped()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username, "Treasurer");
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, username))).StatusCode);
        ApplicationUser user;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            user = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByNameAsync(username))!;
        }
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recipient.GetAsync($"/api/v1/associations/{admin.Tenant}")).StatusCode);
        var members = (await administrator.GetFromJsonAsync<AdministrationPage<MembershipItem>>(
            $"/api/v1/associations/{admin.Tenant}/memberships?limit=1"))!;
        Assert.Single(members.Items);
        Assert.NotNull(members.NextCursor);
        var next = (await administrator.GetFromJsonAsync<AdministrationPage<MembershipItem>>(
            $"/api/v1/associations/{admin.Tenant}/memberships?after={members.NextCursor}&limit=1"))!;
        Assert.Single(next.Items);
        Assert.NotEqual(members.Items[0].UserId, next.Items[0].UserId);
        var invitations = (await administrator.GetFromJsonAsync<AdministrationPage<InvitationItem>>(
            $"/api/v1/associations/{admin.Tenant}/invitations"))!;
        Assert.Equal("accepted", Assert.Single(invitations.Items).Status);
        Assert.Equal(username, invitations.Items[0].Username);
        Assert.Equal(HttpStatusCode.Forbidden, (await administrator.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/memberships")).StatusCode);
    }

    [Fact]
    public async Task LateAcceptanceFailureRollsBackAccountMembershipNoticeAndInvitation()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        await using var owner = new NpgsqlConnection(database.MigratorConnectionString);
        await owner.OpenAsync();
        await using (var constraint = new NpgsqlCommand("ALTER TABLE komunidad.privacy_acknowledgments ADD CONSTRAINT synthetic_reject CHECK (false) NOT VALID", owner))
        {
            await constraint.ExecuteNonQueryAsync();
        }
        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            await Assert.ThrowsAsync<DbUpdateException>(() => scope.ServiceProvider.GetRequiredService<IInvitationService>()
                .AcceptAsync(Acceptance(invitation, username), CancellationToken.None));
        }
        finally
        {
            await using var remove = new NpgsqlCommand("ALTER TABLE komunidad.privacy_acknowledgments DROP CONSTRAINT synthetic_reject", owner);
            await remove.ExecuteNonQueryAsync();
        }
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByNameAsync(username));
            Assert.True((await scope.ServiceProvider.GetRequiredService<IAuditVerifier>().VerifyTenantAsync(admin.Tenant, CancellationToken.None)).IsValid);
        }
        await using var context = database.CreateContext(admin.Tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Null((await context.Invitations.SingleAsync()).AcceptedAt);
        Assert.Equal(1, await context.Memberships.CountAsync());
        Assert.Empty(await context.PrivacyAcknowledgments.ToListAsync());
    }

    [Fact]
    public async Task InvitationAndNoticeTablesHaveRlsAndImmutableGrantData()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        using var recipient = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, "/api/v1/invitations/accept", Acceptance(invitation, username))).StatusCode);
        await using (var other = database.CreateContext(Guid.NewGuid()))
        await using (var transaction = await other.Database.BeginTransactionAsync())
        {
            Assert.Empty(await other.Invitations.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await other.PrivacyAcknowledgments.IgnoreQueryFilters().ToListAsync());
            var freshId = Guid.NewGuid();
            var zeroHash = new string('0', 64);
            var error = await Assert.ThrowsAsync<PostgresException>(() => other.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO komunidad.invitations
                (tenant_id, id, recipient_ciphertext, recipient_hash, token_hash, role, issued_by,
                 issued_at, expires_at, starts_at, purpose, notice_version, notice_hash)
                VALUES ({admin.Tenant}, {freshId}, 'synthetic ciphertext', {zeroHash}, {zeroHash}, 'Owner',
                    {admin.User.Id}, {app.Clock.Now}, {app.Clock.Now.AddDays(1)}, {app.Clock.Now},
                    'onboarding', 'synthetic-v1', {zeroHash})
                """));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
        foreach (var sql in new[]
                 {
                     "UPDATE komunidad.invitations SET role = 'AssociationAdmin'",
                     "UPDATE komunidad.invitations SET token_hash = repeat('0', 64)",
                     "DELETE FROM komunidad.invitations",
                     "UPDATE komunidad.privacy_acknowledgments SET notice_version = 'forged'",
                     "DELETE FROM komunidad.privacy_acknowledgments"
                 })
        {
            await using var context = database.CreateContext(admin.Tenant);
            await using var transaction = await context.Database.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync(sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    [Fact]
    public async Task ChangedNoticeRequiresFreshInvitationAndCannotBeSilentlyAcknowledged()
    {
        var admin = await AdministratorAsync();
        using var administrator = admin.Client;
        var username = "new-" + Guid.NewGuid().ToString("N");
        var invitation = await InviteAsync(administrator, admin.Tenant, username);
        await using var changed = app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Privacy:NoticeVersion"] = "synthetic-v2",
                ["Privacy:NoticeText"] = "Different synthetic notice."
            })));
        using var client = changed.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false
        });
        var notice = (await client.GetFromJsonAsync<PrivacyNotice>("/api/v1/privacy-notice"))!;
        Assert.Equal("synthetic-v2", notice.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, "/api/v1/invitations/accept",
            Acceptance(invitation, username) with { PrivacyNoticeVersion = notice.Version })).StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByNameAsync(username));
    }

    private static string Totp(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var buffer = 0;
        var bits = 0;
        var key = new List<byte>();
        foreach (var letter in base32)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(letter);
            bits += 5;
            if (bits >= 8) { bits -= 8; key.Add((byte)(buffer >> bits)); }
        }
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        if (BitConverter.IsLittleEndian) { Array.Reverse(counter); }
        var hash = HMACSHA1.HashData(key.ToArray(), counter);
        var offset = hash[^1] & 15;
        var value = ((hash[offset] & 127) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }
}
