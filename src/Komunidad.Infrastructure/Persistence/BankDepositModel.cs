using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Persistence;

internal static class BankDepositModel
{
    internal static void Configure(ModelBuilder model, KomunidadDbContext context)
    {
        var deposits = model.Entity<BankDeposit>();
        deposits.ToTable("bank_deposits", table =>
        {
            table.HasCheckConstraint("ck_bank_deposit_amount", $"amount_centavos BETWEEN 1 AND {OfficePayment.MaxCentavos}");
            table.HasCheckConstraint("ck_bank_deposit_proof",
                $"proof_type IN ('image/png', 'image/jpeg') AND octet_length(proof) BETWEEN 1 AND {BankDeposit.MaxProofBytes} AND proof_sha256 ~ '^[0-9a-f]{{64}}$'");
            table.HasCheckConstraint("ck_bank_deposit_details", "length(btrim(bank)) > 0 AND length(btrim(reference)) > 0 AND isfinite(submitted_at)");
        });
        deposits.HasKey(x => new { x.TenantId, x.Id });
        deposits.Property(x => x.TenantId).HasColumnName("tenant_id");
        deposits.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        deposits.Property(x => x.Sequence).HasColumnName("sequence").UseIdentityAlwaysColumn();
        deposits.Property(x => x.UnitId).HasColumnName("unit_id");
        deposits.Property(x => x.SubmittedBy).HasColumnName("submitted_by");
        deposits.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        deposits.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        deposits.Property(x => x.Bank).HasColumnName("bank").HasMaxLength(60);
        deposits.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(80);
        deposits.Property(x => x.ProofType).HasColumnName("proof_type").HasMaxLength(16);
        deposits.Property(x => x.Proof).HasColumnName("proof");
        deposits.Property(x => x.ProofSha256).HasColumnName("proof_sha256").HasMaxLength(64);
        deposits.HasOne<Unit>().WithMany().HasForeignKey(x => new { x.TenantId, x.UnitId }).OnDelete(DeleteBehavior.Restrict);
        deposits.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
        deposits.HasIndex(x => new { x.TenantId, x.UnitId, x.SubmittedBy, x.Sequence });
        deposits.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var decisions = model.Entity<BankDepositDecision>();
        decisions.ToTable("bank_deposit_decisions", table =>
        {
            table.HasCheckConstraint("ck_bank_deposit_decision_reason",
                "(approved AND rejection_reason IS NULL) OR (NOT approved AND rejection_reason IS NOT NULL AND length(btrim(rejection_reason)) > 0)");
            table.HasCheckConstraint("ck_bank_deposit_decision_date", "isfinite(decided_at) AND decided_on = (decided_at AT TIME ZONE 'Asia/Manila')::date");
        });
        decisions.HasKey(x => new { x.TenantId, x.DepositId });
        decisions.Property(x => x.TenantId).HasColumnName("tenant_id");
        decisions.Property(x => x.DepositId).HasColumnName("deposit_id");
        decisions.Property(x => x.Approved).HasColumnName("approved");
        decisions.Property(x => x.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(240);
        decisions.Property(x => x.Bank).HasColumnName("bank").HasMaxLength(60);
        decisions.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(80);
        decisions.Property(x => x.DecidedBy).HasColumnName("decided_by");
        decisions.Property(x => x.DecidedAt).HasColumnName("decided_at");
        decisions.Property(x => x.DecidedOn).HasColumnName("decided_on");
        decisions.HasOne<BankDeposit>().WithOne().HasForeignKey<BankDepositDecision>(x => new { x.TenantId, Id = x.DepositId })
            .OnDelete(DeleteBehavior.Restrict);
        decisions.HasIndex(x => new { x.TenantId, x.Bank, x.Reference }).HasFilter("approved");
        decisions.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var matches = model.Entity<BankDepositMatch>();
        matches.ToTable("bank_deposit_matches", table =>
        {
            table.HasCheckConstraint("ck_bank_deposit_match_date", """
                isfinite(matched_at) AND isfinite(statement_on) AND statement_on <= (matched_at AT TIME ZONE 'Asia/Manila')::date
                """);
            table.HasCheckConstraint("ck_bank_deposit_match_reference", "length(btrim(statement_reference)) > 0");
        });
        matches.HasKey(x => new { x.TenantId, x.DepositId });
        matches.Property(x => x.TenantId).HasColumnName("tenant_id");
        matches.Property(x => x.DepositId).HasColumnName("deposit_id");
        matches.Property(x => x.Bank).HasColumnName("bank").HasMaxLength(60);
        matches.Property(x => x.StatementOn).HasColumnName("statement_on");
        matches.Property(x => x.StatementReference).HasColumnName("statement_reference").HasMaxLength(80);
        matches.Property(x => x.AmountCentavos).HasColumnName("amount_centavos");
        matches.Property(x => x.MatchedBy).HasColumnName("matched_by");
        matches.Property(x => x.MatchedAt).HasColumnName("matched_at");
        matches.HasOne<BankDepositDecision>().WithOne().HasForeignKey<BankDepositMatch>(x => new { x.TenantId, x.DepositId })
            .OnDelete(DeleteBehavior.Restrict);
        matches.HasIndex(x => new { x.TenantId, x.Bank, x.StatementOn, x.StatementReference });
        matches.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);

        var corrections = model.Entity<BankDepositCorrection>();
        corrections.ToTable("bank_deposit_corrections", table =>
        {
            table.HasCheckConstraint("ck_bank_deposit_correction_date",
                "isfinite(corrected_at) AND corrected_on = (corrected_at AT TIME ZONE 'Asia/Manila')::date");
            table.HasCheckConstraint("ck_bank_deposit_correction_reason", "length(btrim(reason)) > 0 AND reason !~ '[[:cntrl:]]'");
        });
        corrections.HasKey(x => new { x.TenantId, x.DepositId });
        corrections.Property(x => x.TenantId).HasColumnName("tenant_id");
        corrections.Property(x => x.DepositId).HasColumnName("deposit_id");
        corrections.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        corrections.HasIndex(x => new { x.TenantId, x.Id }).IsUnique();
        corrections.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(240);
        corrections.Property(x => x.CorrectedBy).HasColumnName("corrected_by");
        corrections.Property(x => x.CorrectedAt).HasColumnName("corrected_at");
        corrections.Property(x => x.CorrectedOn).HasColumnName("corrected_on");
        corrections.HasOne<BankDepositDecision>().WithOne().HasForeignKey<BankDepositCorrection>(x => new { x.TenantId, x.DepositId })
            .OnDelete(DeleteBehavior.Restrict);
        corrections.HasQueryFilter(x => x.TenantId == context.CurrentTenantId);
    }
}
