using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace AssetEmailNotifications
{
    public interface IEmailService
    {
        Task SendEmailAsync(string toEmail, string subject, string body);

        Task<List<string>> GetOrgUserEmailsAsync(int organizationId);

        Task CheckMaintenanceDueAsync();

        Task CheckAssetEndDateFromRequestAsync();

        Task CheckDepreciationAsync(int orgId, CancellationToken cancellationToken);

        double CalculateDepreciation(DateTime purchaseDate, int depreciationMonths, decimal cost);

        Task<List<int>> GetAllOrganizationIdsAsync();
    }

}
