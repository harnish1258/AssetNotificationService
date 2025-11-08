using System.Data.SqlClient;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;

namespace AssetEmailNotifications
{
    public class EmailService : IEmailService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailService> _logger;
        private readonly EmailSettings _emailSettings;
        private readonly string _connectionString;

        public EmailService(IConfiguration configuration, ILogger<EmailService> logger, EmailSettings emailSettings)
        {
            _configuration = configuration;
            _logger = logger;
            _connectionString = configuration.GetConnectionString("DefaultConnection");
            _emailSettings = emailSettings;
        }

        public string BuildCommonEmailTemplate(string title, string messageBody)
        {
            return $@"
<!DOCTYPE html>
<html>
<head>
    <style>
        .email-container {{
            font-family: Arial, Helvetica, sans-serif;
            max-width: 600px;
            margin: auto;
            padding: 20px;
            border: 1px solid #dedede;
            border-radius: 8px;
            background: #ffffff;
        }}
        .header {{
            background: #4c6ef5;
            color: white;
            padding: 15px;
            text-align: center;
            font-size: 20px;
            font-weight: bold;
            border-radius: 8px 8px 0 0;
        }}
        .body {{
            padding: 20px;
            color: #333333;
            font-size: 16px;
            line-height: 1.5;
        }}
        .footer {{
            margin-top: 20px;
            text-align: center;
            font-size: 13px;
            color: #777777;
        }}
        .highlight {{
            font-weight: bold;
            color: #000000;
        }}
    </style>
</head>
<body>
    <div class='email-container'>
        <div class='header'>{title}</div>
        <div class='body'>
            {messageBody}
            <br/><br/>
            Regards,<br/>
            <span class='highlight'>Asset Management System</span>
        </div>
        <div class='footer'>
            This is an automated email. Please do not reply.
        </div>
    </div>
</body>
</html>";
        }

        public async Task SendEmailTemplateAsync(string toEmail, string title, string messageBody, List<string>? ccEmails = null)
        {
            string htmlBody = BuildCommonEmailTemplate(title, messageBody);
            await SendEmailAsync(toEmail, title, htmlBody, ccEmails);
        }

        public async Task SendEmailAsync(string toEmail, string subject, string body, List<string>? ccEmails = null)
        {
            if (string.IsNullOrWhiteSpace(toEmail))
            {
                _logger.LogWarning("Cannot send email: toEmail is empty or null. Subject: {Subject}", subject);
                return;
            }

            try
            {
                using var smtpClient = new SmtpClient(_emailSettings.Host, _emailSettings.Port)
                {
                    Credentials = new NetworkCredential(_emailSettings.UserName, _emailSettings.Password),
                    EnableSsl = _emailSettings.EnableSsl,
                    Timeout = 30000
                };

                var mailMessage = new MailMessage
                {
                    From = new MailAddress(_emailSettings.FromEmail, _emailSettings.FromName),
                    Subject = subject,
                    Body = body,
                    IsBodyHtml = true
                };

                mailMessage.To.Add(new MailAddress(toEmail));

                if (ccEmails != null)
                {
                    foreach (var cc in ccEmails)
                    {
                        if (!string.IsNullOrWhiteSpace(cc))
                            mailMessage.CC.Add(new MailAddress(cc));
                    }
                }

                await smtpClient.SendMailAsync(mailMessage);
                _logger.LogInformation("Email sent successfully to {Email}", toEmail);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send email to {Email}", toEmail);
                throw;
            }
        }

        public async Task<List<string>> GetOrgUserEmailsAsync(int organizationId)
        {
            var emails = new List<string>();

            using var con = new SqlConnection(_connectionString);
            await con.OpenAsync();

            string query = @"
        SELECT Email 
        FROM [User]
        WHERE OrganizationId = @OrgId
          AND UserTypeId IN (1, 2, 3)   -- 1=BusinessOwner, 2=Employee, 3=Manager (example)
          AND Email IS NOT NULL
          AND Email <> ''
    ";

            using var cmd = new SqlCommand(query, con);
            cmd.Parameters.AddWithValue("@OrgId", organizationId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                emails.Add(reader["Email"].ToString()!);
            }

            return emails;
        }

        public async Task CheckMaintenanceDueAsync()
        {
            using var con = new SqlConnection(_connectionString);
            await con.OpenAsync();

            string query = @"
            SELECT 
                a.AssetId, 
                a.OrganizationId, 
                a.Name, 
                m.MaintenanceScheduleDate
            FROM Asset a
            INNER JOIN Maintenance m 
                ON a.MaintenanceId = m.MaintenanceId
                AND a.OrganizationId = m.OrganizationId
            WHERE CAST(m.MaintenanceScheduleDate AS DATE) = CAST(GETDATE() AS DATE);";

            using var cmd = new SqlCommand(query, con);
            using var reader = await cmd.ExecuteReaderAsync();

            if (!reader.HasRows)
            {
                _logger.LogInformation("No maintenance due today.");
                return;
            }

            while (await reader.ReadAsync())
            {
                string assetName = reader["Name"] != DBNull.Value
                         ? reader["Name"].ToString()
                         : "Unknown Asset";

                DateTime maintenanceDate = reader["MaintenanceScheduleDate"] != DBNull.Value
                    ? Convert.ToDateTime(reader["MaintenanceScheduleDate"])
                    : DateTime.MinValue;

                int orgId = reader["OrganizationId"] != DBNull.Value
                    ? Convert.ToInt32(reader["OrganizationId"])
                    : 0;

                if (orgId == 0)
                {
                    _logger.LogWarning("Skipping asset '{0}' due to missing OrganizationId.", assetName);
                    continue;
                }


                List<string> emails = await GetOrgUserEmailsAsync(orgId);
                if (emails == null || emails.Count == 0)
                {
                    _logger.LogWarning("No valid user emails found for OrgId: {0}", orgId);
                    continue;
                }

                var ccRecipients = new List<string>
                 {
                     "prenarayan@rlogical.com",
                     "harnish.patel@rlogical.com"
                 };

                foreach (var email in emails)
                {
                    await SendEmailTemplateAsync(
                        email,
                        "Asset Maintenance Due Today",
                        $"Your asset '<b>{assetName}</b>' is scheduled for maintenance today ({maintenanceDate:dd MMM yyyy}).",
                        ccRecipients
                    );

                    _logger.LogInformation("Maintenance Email Sent to {0} for Asset: {1}", email, assetName);
                }
            }
        }

        public async Task CheckAssetEndDateFromRequestAsync()
        {
            using var con = new SqlConnection(_connectionString);
            await con.OpenAsync();

            string query = @"
                SELECT 
                    ar.AssetId,
                    ar.OrgId,
                    ar.EndDate,
                    a.Name AS AssetName
                FROM AssetRequest ar
                INNER JOIN Asset a ON ar.AssetId = a.AssetId AND ar.OrgId = a.OrganizationId
                WHERE ar.Status = 'Assigned'
                  AND CAST(ar.EndDate AS DATE) = CAST(GETDATE() AS DATE)";

            var cmd = new SqlCommand(query, con);
            using var reader = await cmd.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {

                int assetId = Convert.ToInt32(reader["AssetId"]);
                int orgId = Convert.ToInt32(reader["OrgId"]);
                string assetName = reader["AssetName"].ToString();
                DateTime endDate = Convert.ToDateTime(reader["EndDate"]);

                List<string> emails = await GetOrgUserEmailsAsync(orgId);
                if (emails == null || emails.Count == 0)
                {
                    _logger.LogWarning("No valid user emails found for OrgId: {0}", orgId);
                    continue;
                }

                var ccRecipients = new List<string>
                 {
                     "prenarayan@rlogical.com",
                     "harnish.patel@rlogical.com"
                 };

                foreach (var email in emails)
                {
                    await SendEmailTemplateAsync(
                        email,
                         "Asset End Date Notification",
                        $"Asset <b>{assetName}</b> has reached its end date today ({endDate:dd MMM yyyy}).",
                        ccRecipients
                    );

                    _logger.LogInformation("Maintenance Email Sent to {0} for Asset: {1}", email, assetName);
                }
            }
        }

        public async Task CheckDepreciationAsync(CancellationToken cancellationToken)
        {
            using var con = new SqlConnection(_connectionString);
            await con.OpenAsync(cancellationToken);

            string query = @"SELECT AssetId, OrganizationId FROM Asset WHERE ActiveStatus = 1";

            using var cmd = new SqlCommand(query, con);
            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);

            var assets = new List<(int AssetId, int OrgId)>();
            while (await reader.ReadAsync(cancellationToken))
            {
                assets.Add((reader.GetInt32(0), reader.GetInt32(1)));
            }

            foreach (var asset in assets)
            {
                double percent = await GetDepreciationPercentage(asset.OrgId, asset.AssetId);

                if (percent >= 95)
                {
                    List<string> emails = await GetOrgUserEmailsAsync(asset.OrgId);
                    if (emails == null || emails.Count == 0)
                    {
                        _logger.LogWarning("No valid user emails found for OrgId: {0}", asset.OrgId);
                        continue;
                    }

                    var ccRecipients = new List<string>
                 {
                     "prenarayan@rlogical.com",
                     "harnish.patel@rlogical.com"
                 };

                    foreach (var email in emails)
                    {
                        await SendEmailTemplateAsync(
                            email,
                            "Asset Depreciation Alert",
                            $"Asset ID {asset.AssetId} has reached {percent}% depreciation.",
                            ccRecipients
                        );

                        _logger.LogInformation("Maintenance Email Sent to {0} for Asset: {1}", email, asset.AssetId);
                    }
                }
            }
        }

        public async Task<double> GetDepreciationPercentage(int orgId, int assetId)
        {
            using var con = new SqlConnection(_connectionString);
            await con.OpenAsync();

            string query = @"
        SELECT 
            cd.Total AS TotalUnits,
            (
                SELECT ISNULL(SUM(ar.ConsumedUnit), 0)
                FROM AssetRequest ar
                WHERE ar.AssetId = cd.AssetId 
                  AND ar.OrgId = @OrgId
            ) AS ConsumedUnits
        FROM ConsumableDetails cd
        WHERE cd.AssetId = @AssetId";

            using var cmd = new SqlCommand(query, con);
            cmd.Parameters.AddWithValue("@OrgId", orgId);
            cmd.Parameters.AddWithValue("@AssetId", assetId);

            using var reader = await cmd.ExecuteReaderAsync();
            if (!reader.Read())
                return 0;

            int totalUnits = reader["TotalUnits"] != DBNull.Value
                ? Convert.ToInt32(reader["TotalUnits"])
                : 0;

            int consumedUnits = reader["ConsumedUnits"] != DBNull.Value
                ? Convert.ToInt32(reader["ConsumedUnits"])
                : 0;

            if (totalUnits == 0)
                return 0;

            double percent = (double)consumedUnits / totalUnits * 100;
            return Math.Round(percent, 2);
        }


    }
}
