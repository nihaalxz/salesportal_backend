using Microsoft.AspNetCore.Authentication;
using TexasVisaChecker.Security;
using TexasVisaChecker.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<LiveVisaCheckerOptions>(
    builder.Configuration.GetSection(LiveVisaCheckerOptions.SectionName));

builder.Services.AddSingleton<BrowserManager>();
builder.Services.AddSingleton<IBahrainVisaChecker, BahrainVisaChecker>();

builder.Services
    .AddAuthentication(InternalAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, InternalAuthenticationHandler>(
        InternalAuthenticationHandler.SchemeName, null);

builder.Services.AddAuthorization();
builder.Services.AddControllers();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program { }
