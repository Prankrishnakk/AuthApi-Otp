using MimeKit;
using MailKit.Net.Smtp;
using Auth_Api.Interfaces;

public class MailKitEmailService : IEmailService
{
    private readonly IConfiguration _config;
    public MailKitEmailService(IConfiguration config)
    {
        _config = config;
    }

    public async Task SendEmailAsync(string to, string subject, string body)
    {
        var emailSettings = _config.GetSection("Smtp");
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(emailSettings["FromName"], emailSettings["FromEmail"]));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;

        message.Body = new BodyBuilder { HtmlBody = body }.ToMessageBody();

        using var client = new SmtpClient();

        try
        {
           
            await client.ConnectAsync(emailSettings["Host"], int.Parse(emailSettings["Port"]), false);
            await client.AuthenticateAsync(emailSettings["Username"], emailSettings["Password"]);
            await client.SendAsync(message);
            await client.DisconnectAsync(true);
        }
        catch (Exception ex)
        {
            Console.WriteLine("SMTP error: " + ex.Message);
            throw;
        }
    }
}
