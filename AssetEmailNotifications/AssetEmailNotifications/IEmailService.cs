using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace AssetEmailNotifications
{
    public interface IEmailService
    {
        Task SendEmailAsync(string toEmail, string subject, string body, List<string>? ccEmails = null);

        Task<List<string>> GetOrgUserEmailsAsync(int organizationId);

        Task CheckMaintenanceDueAsync();

        Task CheckAssetEndDateFromRequestAsync();

        Task CheckDepreciationAsync(CancellationToken cancellationToken);

        Task<double> GetDepreciationPercentage(int orgId, int assetId);
    }

}
