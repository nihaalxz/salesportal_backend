using MailKit.Security;
using TexasPortal.Application.Sales.Notifications;
using Xunit;

namespace TexasPortal.UnitTests.Sales;

public class NotificationHelperSmtpTests
{
    [Fact]
    public void GetSmtpSecurityOption_UsesStartTlsOnPort587_AndSslOnPort465()
    {
        Assert.Equal(SecureSocketOptions.StartTls, NotificationHelper.GetSmtpSecurityOption(587, true));
        Assert.Equal(SecureSocketOptions.StartTlsWhenAvailable, NotificationHelper.GetSmtpSecurityOption(587, false));
        Assert.Equal(SecureSocketOptions.SslOnConnect, NotificationHelper.GetSmtpSecurityOption(465, true));
    }

    [Fact]
    public void ResolveSmtpUsername_PrefersSmtpUsername_AndFallsBackToSenderEmail()
    {
        var origUser = NotificationHelper.SmtpUsername;
        var origSender = NotificationHelper.SenderEmail;
        try
        {
            NotificationHelper.SenderEmail = "info@sales.texastravels.bh";
            NotificationHelper.SmtpUsername = "";
            Assert.Equal("info@sales.texastravels.bh", NotificationHelper.ResolveSmtpUsername());

            NotificationHelper.SmtpUsername = "aefbc8001@smtp-brevo.com";
            Assert.Equal("aefbc8001@smtp-brevo.com", NotificationHelper.ResolveSmtpUsername());
        }
        finally
        {
            NotificationHelper.SmtpUsername = origUser;
            NotificationHelper.SenderEmail = origSender;
        }
    }
}
