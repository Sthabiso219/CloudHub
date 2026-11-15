
using System;
using System.Configuration;
using System.Diagnostics;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;

namespace CloudHub.Services
{
    public class EmailService
    {
        public Task SendVerificationEmailAsync(
            string recipientEmail,
            string firstName,
            string verificationLink)
        {
            string body =
                "Hello " + firstName + ",\n\n" +
                "Welcome to CloudHub!\n\n" +
                "Verify your email address using this link:\n" +
                verificationLink +
                "\n\nThis link expires in 24 hours.\n\n" +
                "If you did not register, ignore this message." +
                "\n\nCloudHub Team";

            return SendEmailAsync(
                recipientEmail,
                "CloudHub - Verify Your Email Address",
                body);
        }

        public Task SendVerificationOtpAsync(
            string recipientEmail,
            string firstName,
            string otp)
        {
            string body =
                "Hello " + firstName + ",\n\n" +
                "Your CloudHub email verification code is: " +
                otp + "\n\n" +
                "This code expires in 10 minutes. " +
                "Do not share it with anyone.\n\n" +
                "If you did not create an account, " +
                "ignore this message.\n\nCloudHub Team";

            return SendEmailAsync(
                recipientEmail,
                "CloudHub - Your verification code",
                body);
        }

        // NEW: Password setup verification for
        // customers who registered through Google.
        public Task SendPasswordSetupOtpAsync(
            string recipientEmail,
            string firstName,
            string otp)
        {
            string body =
                "Hello " + firstName + ",\n\n" +
                "We received a request to create a " +
                "CloudHub password for your account.\n\n" +
                "Your password setup verification code is: " +
                otp + "\n\n" +
                "This code expires in 10 minutes.\n" +
                "Do not share this code with anyone.\n\n" +
                "If you did not request this, " +
                "you can ignore this email.\n\n" +
                "CloudHub Team";

            return SendEmailAsync(
                recipientEmail,
                "CloudHub - Password Setup Verification",
                body);
        }

        public Task SendPasswordResetEmailAsync(
            string recipientEmail,
            string firstName,
            string resetLink)
        {
            string body =
                "Hello " + firstName + ",\n\n" +
                "We received a request to reset " +
                "your CloudHub password.\n\n" +
                "Open this link:\n" +
                resetLink +
                "\n\nThis link expires in 30 minutes.\n\n" +
                "If you did not request this, " +
                "ignore this email.\n\nCloudHub Team";

            return SendEmailAsync(
                recipientEmail,
                "CloudHub - Reset Your Password",
                body);
        }

        public Task SendWelcomeEmailAsync(
            string recipientEmail,
            string firstName,
            string planName,
            string loginUrl)
        {
            Uri uri;

            if (string.IsNullOrWhiteSpace(loginUrl) ||
                !Uri.TryCreate(
                    loginUrl,
                    UriKind.Absolute,
                    out uri) ||
                (uri.Scheme != Uri.UriSchemeHttps &&
                 uri.Host != "localhost"))
            {
                throw new ArgumentException(
                    "A valid HTTPS login URL is required.",
                    nameof(loginUrl));
            }

            string plain =
                "Welcome to CloudHub, " + firstName + "!\n\n" +
                "Your account is verified and " +
                "your hosting plan is active.\n" +
                "Plan: " + planName + "\n" +
                "Email: " + recipientEmail + "\n\n" +
                "Access your account: " + loginUrl +
                "\n\nThe CloudHub Team";

            string html = CloudHubWelcomeEmail.Build(
                firstName,
                recipientEmail,
                planName,
                loginUrl);

            return SendEmailAsync(
                recipientEmail,
                "Welcome to CloudHub | Your Account Is Ready",
                plain,
                html);
        }

        // NEW: Notification after password creation.
        public Task SendPasswordCreatedNoticeAsync(
            string recipientEmail,
            string firstName)
        {
            string body =
                "Hello " + firstName + ",\n\n" +
                "A CloudHub password has been created " +
                "for your account.\n\n" +
                "You can now sign in using your email " +
                "and password or your connected Google account.\n\n" +
                "If you did not make this change, " +
                "contact CloudHub support immediately.\n\n" +
                "CloudHub Team";

            return SendEmailAsync(
                recipientEmail,
                "CloudHub - Password Created",
                body);
        }

        private static string RequiredSetting(string name)
        {
            string value =
                ConfigurationManager.AppSettings[name];

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ConfigurationErrorsException(
                    "Missing email setting: " + name);
            }

            return value.Trim();
        }

        private async Task SendEmailAsync(
            string recipientEmail,
            string subject,
            string body,
            string htmlBody = null)
        {
            string host = RequiredSetting("SmtpHost");

            int port;

            if (!int.TryParse(
                RequiredSetting("SmtpPort"),
                out port) ||
                port < 1 ||
                port > 65535)
            {
                throw new ConfigurationErrorsException(
                    "SmtpPort must be a valid port number.");
            }

            string username =
                RequiredSetting("SmtpUsername");

            string password =
                Environment.GetEnvironmentVariable(
                    "CLOUDHUB_SMTP_PASSWORD");

            if (string.IsNullOrWhiteSpace(password))
            {
                password = RequiredSetting("SmtpPassword");
            }

            string fromEmail =
                RequiredSetting("SmtpFromEmail");

            bool enableSsl;

            if (!bool.TryParse(
                RequiredSetting("SmtpEnableSsl"),
                out enableSsl))
            {
                throw new ConfigurationErrorsException(
                    "SmtpEnableSsl must be true or false.");
            }

            using (var message = new MailMessage())
            {
                message.From =
                    new MailAddress(fromEmail, "CloudHub");

                message.To.Add(recipientEmail);
                message.Subject = subject;
                message.Body = body;
                message.IsBodyHtml = false;

                if (!string.IsNullOrWhiteSpace(htmlBody))
                {
                    message.AlternateViews.Add(
                        AlternateView.CreateAlternateViewFromString(
                            body, null, "text/plain"));

                    message.AlternateViews.Add(
                        AlternateView.CreateAlternateViewFromString(
                            htmlBody, null, "text/html"));
                }

                using (var client =
                    new SmtpClient(host, port))
                {
                    client.EnableSsl = enableSsl;
                    client.UseDefaultCredentials = false;

                    client.Credentials =
                        new NetworkCredential(
                            username, password);

                    client.DeliveryMethod =
                        SmtpDeliveryMethod.Network;

                    client.Timeout = 20000;

                    try
                    {
                        await client.SendMailAsync(message);

                        Trace.TraceInformation(
                            "CloudHub SMTP accepted a message " +
                            "for delivery.");
                    }
                    catch (SmtpException ex)
                    {
                        Trace.TraceError(
                            "CloudHub SMTP failed: " + ex);

                        throw;
                    }
                }
            }
        }
    }
}
