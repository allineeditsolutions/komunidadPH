using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;

namespace Komunidad.Api.Security;

public sealed class ConfiguredPrivacyNotice(IConfiguration configuration) : IPrivacyNoticeProvider
{
    public PrivacyNotice GetCurrent()
    {
        var version = configuration["Privacy:NoticeVersion"];
        var text = configuration["Privacy:NoticeText"];
        if (string.IsNullOrWhiteSpace(version) || version.Length > 80 || string.IsNullOrWhiteSpace(text) || text.Length > 200000)
        {
            throw new AdministrationException("invitation.privacy_notice_unavailable", AdministrationError.Unavailable);
        }
        return new PrivacyNotice(version, text, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }
}
