
using System.Configuration;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;

namespace CloudHub.Services
{
    public static class PasswordSetupEmailService
    {
        public static async Task SendCodeAsync(
            string email,
            string code)
        {
            string host =
                ConfigurationManager.AppSettings["SecuritySmtpHost"];

            string portText =
                ConfigurationManager.AppSettings["SecuritySmtpPort"];

            string username =
                ConfigurationManager.AppSettings["SecuritySmtpUser"];

            string password =
                ConfigurationManager.AppSettings["SecuritySmtpPassword"];

            string sender =
                ConfigurationManager.AppSettings["SecuritySmtpFrom"];

            int port;

            if (string.IsNullOrWhiteSpace(host) ||
                string.IsNullOrWhiteSpace(username) ||
                string.IsNullOrWhiteSpace(password) ||
                string.IsNullOrWhiteSpace(sender) ||
                !int.TryParse(portText, out port))
            {
                throw new ConfigurationErrorsException(
                    "Password setup SMTP settings are missing.");
            }

            using (var message = new MailMessage())
            {
                message.From = new MailAddress(sender);
                message.To.Add(email);

                message.Subject =
                    "CloudHub - Password Setup Verification";

                message.Body =
                    "Your CloudHub password setup code is: " +
                    code +
                    "\n\nThis code expires in 10 minutes." +
                    "\nIf you did not request this, ignore this email.";

                using (var smtp = new SmtpClient(host, port))
                {
                    smtp.EnableSsl = true;
                    smtp.UseDefaultCredentials = false;
                    smtp.Credentials =
                        new NetworkCredential(username, password);

                    await smtp.SendMailAsync(message);
                }
            }
        }
    }
}
