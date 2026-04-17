using MailKit.Net.Smtp;
using Microsoft.Extensions.Configuration;
using MimeKit;

namespace SecureHRM.Services
{
    public class EmailService
    {
        private readonly IConfiguration _config;

        public EmailService(IConfiguration config)
        {
            _config = config;
        }

        public async Task SendEmailAsync(string toEmail, string subject, string body)
        {
            string senderName = _config["EmailSettings:SenderName"] ?? string.Empty;
            string senderEmail = _config["EmailSettings:SenderEmail"] ?? string.Empty;
            string mailServer = _config["EmailSettings:MailServer"] ?? string.Empty;
            string mailPort = _config["EmailSettings:MailPort"] ?? string.Empty;
            string senderPassword = _config["EmailSettings:SenderPassword"] ?? string.Empty;

            if (new[] { senderName, senderEmail, mailServer, mailPort, senderPassword }.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidOperationException("Thiếu cấu hình EmailSettings. Hãy cấu hình qua user-secrets hoặc biến môi trường.");
            }

            if (!int.TryParse(mailPort, out var port))
            {
                throw new InvalidOperationException("EmailSettings:MailPort không hợp lệ.");
            }

            var email = new MimeMessage();
            email.From.Add(new MailboxAddress(senderName, senderEmail));
            email.To.Add(MailboxAddress.Parse(toEmail));
            email.Subject = subject;
            email.Body = new BodyBuilder { HtmlBody = body }.ToMessageBody();

            using var smtp = new SmtpClient();
            await smtp.ConnectAsync(mailServer, port, MailKit.Security.SecureSocketOptions.StartTls);
            await smtp.AuthenticateAsync(senderEmail, senderPassword);
            await smtp.SendAsync(email);
            await smtp.DisconnectAsync(true);
        }
    }
}
