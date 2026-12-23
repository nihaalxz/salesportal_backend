using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TexasPortal.Application.Common.Interfaces;
using TexasPortal.Application.Persistence;
using TexasPortal.Application.Sales;
using TexasPortal.Application.Sales.Queries;
using TexasPortal.Application.Sales.Visas;
using TexasPortal.Application.Sales.Bookings.OtherServices.CreateOtherServiceBooking;
using TexasPortal.Application.Sales.Bookings.Hotels.CreateHotelBooking;
using TexasPortal.Application.Sales.Bookings.Flights.CreateFlightBooking;
using TexasPortal.Application.Sales.Bookings.Visas.CreateVisaBooking;
using TexasPortal.Application.Sales.Bookings.Vfs.CreateVfsAppointment;
using TexasPortal.Application.Sales.Bookings.Holidays.CreateHolidayPackage;
using TexasPortal.Application.Sales.Bookings.Transports.CreateTransportation;
using TexasPortal.Application.Sales.Heads.CreateHead;
using TexasPortal.Application.Sales.Heads.UpdateHead;
using TexasPortal.Application.Sales.Leads.CreateLead;
using TexasPortal.Application.Sales.Leads.UpdateLead;
using TexasPortal.Application.Sales.Leads.ArchiveLead;
using TexasPortal.Application.Sales.Receipts.CreateReceipt;
using TexasPortal.Application.Sales.Receipts.UpdateReceiptStatus;
using TexasPortal.Application.Sales.Disputes.ResolveDispute;
using TexasPortal.Application.Sales.Disputes.CreateDispute;
using TexasPortal.Application.Auth;
using TexasPortal.Infrastructure.Persistence;
using TexasPortal.Infrastructure.Services;

namespace TexasPortal.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Server=db67449.public.databaseasp.net; Database=db67449; User Id=db67449; Password=n#7YD2o%5?Qy; Encrypt=True; TrustServerCertificate=True; MultipleActiveResultSets=True;";

        services.AddDbContextFactory<SalesPortalDbContext>(options =>
        {
            options.UseSqlServer(connectionString, sqlOptions =>
            {
                sqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: System.TimeSpan.FromSeconds(30),
                    errorNumbersToAdd: null);
            });
            options.ConfigureWarnings(warnings =>
                warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        }, ServiceLifetime.Scoped);

        services.AddScoped<SalesPortalDbContext>(provider =>
            provider.GetRequiredService<IDbContextFactory<SalesPortalDbContext>>().CreateDbContext());

        services.AddScoped<ISalesPortalDbContext>(provider => provider.GetRequiredService<SalesPortalDbContext>());

        services.AddSingleton<StrictReadOnlySqlInterceptor>();
        var visaReadOnlyConnection = ResolveVisaSelfServiceReadOnlyConnectionString(configuration);
        services.AddDbContext<SalesVisaReadOnlyDbContext>((provider, options) =>
        {
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            options.AddInterceptors(provider.GetRequiredService<StrictReadOnlySqlInterceptor>());
            options.UseSqlServer(visaReadOnlyConnection, sqlOptions =>
            {
                sqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: System.TimeSpan.FromSeconds(30),
                    errorNumbersToAdd: null);
            });
            options.ConfigureWarnings(warnings =>
                warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });
        services.AddScoped<ISalesVisaReadOnlyDbContext>(provider => provider.GetRequiredService<SalesVisaReadOnlyDbContext>());

        services.AddScoped<ISalesPortalDbContextFactory, SalesPortalDbContextFactoryWrapper>();
        services.AddScoped<ITransactionalExecutor, TransactionalExecutor>();
        
        services.AddHttpContextAccessor();
        services.AddHttpClient();
        services.AddMemoryCache();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<TexasPortal.Domain.Common.IDocumentNumberGenerator, DocumentNumberGenerator>();
        services.AddScoped<IAgentsApiClient, AgentsApiClient>();
        services.AddScoped<TexasPortal.Application.Sales.Services.ISupplierCostReconciliationService, TexasPortal.Application.Sales.Services.SupplierCostReconciliationService>();
        services.AddScoped<TexasPortal.Application.Sales.Profit.ISalesmanProfitService, TexasPortal.Application.Sales.Profit.SalesmanProfitService>();
        services.AddScoped<IOperationalAssignmentClient, OperationalAssignmentClient>();
        services.AddHttpClient(OperationalVisaStatusClient.HttpClientName);
        services.AddScoped<IOperationalVisaStatusClient, OperationalVisaStatusClient>();
        services.AddScoped<IVisaSelfServiceService, VisaSelfServiceService>();

        var maxAssistantConcurrent = int.TryParse(configuration["VisaAssistant:MaxConcurrentRequests"], out var parsedMaxConc)
            ? parsedMaxConc
            : 1;
        services.AddSingleton(new VisaAssistantConcurrencyGate(maxAssistantConcurrent));
        services.AddScoped<IOperationalVisaAssistantClient, OperationalVisaAssistantClient>();
        services.AddScoped<IVisaAssistantToolDispatcher, VisaAssistantToolDispatcher>();
        services.AddScoped<IVisaAssistantService, VisaAssistantService>();

        var liveSettings = new LiveVisaCheckerSettings(
            Enabled: bool.TryParse(configuration["LiveVisaChecker:Enabled"], out var liveEnabled) && liveEnabled,
            AutomatedSubmissionEnabled: bool.TryParse(configuration["LiveVisaChecker:AutomatedSubmissionEnabled"], out var autoSub) && autoSub,
            TimeoutSeconds: int.TryParse(configuration["LiveVisaChecker:TimeoutSeconds"], out var liveTimeout) ? liveTimeout : 60,
            MaxConcurrentChecks: int.TryParse(configuration["LiveVisaChecker:MaxConcurrentChecks"], out var liveConc) ? liveConc : 1,
            PersistResults: false,
            OfficialEnquiryUrl: configuration["LiveVisaChecker:OfficialEnquiryUrl"] ?? "https://www.evisa.gov.bh/VISA/visaInput?nav=E01&E01=e");
        services.AddSingleton(liveSettings);
        services.AddSingleton(new BahrainLiveVisaConcurrencyGate(liveSettings.MaxConcurrentChecks));
        services.AddHttpClient(VisaCheckerHttpClient.HttpClientName);
        services.AddScoped<IVisaCheckerHttpClient, VisaCheckerHttpClient>();
        services.AddScoped<IBahrainLiveVisaService, BahrainLiveVisaService>();
        services.AddScoped<ISalesReadService, SalesReadService>();
        services.AddScoped<IOperationsReadService, OperationsReadService>();
        services.AddScoped<IOperationsWriteService, OperationsWriteService>();
        services.AddScoped<ISalesEntriesNotificationService, TexasPortal.Infrastructure.Notifications.SalesEntriesNotificationService>();
        services.AddScoped<ILedgerNotificationService, TexasPortal.Infrastructure.Notifications.LedgerNotificationService>();
        services.AddScoped<IWalletNotificationService, TexasPortal.Infrastructure.Notifications.WalletNotificationService>();
        services.AddScoped<IOutstandingNotificationService, TexasPortal.Infrastructure.Notifications.OutstandingNotificationService>();
        services.AddScoped<IReceiptNotificationService, TexasPortal.Infrastructure.Notifications.ReceiptNotificationService>();
        services.AddScoped<IOperationalQueueNotificationService, TexasPortal.Infrastructure.Notifications.OperationalQueueNotificationService>();
        services.AddScoped<IDashboardRefreshCoordinator, TexasPortal.Infrastructure.Notifications.DashboardRefreshCoordinator>();
        services.AddScoped<TexasPortal.Application.Sales.Receivables.ICreditPolicyService, TexasPortal.Application.Sales.Receivables.CreditPolicyService>();
        services.AddScoped<TexasPortal.Application.Sales.Receivables.IReceivableService, TexasPortal.Application.Sales.Receivables.ReceivableService>();
        services.AddScoped<TexasPortal.Application.Sales.Receivables.IReceiptService, TexasPortal.Application.Sales.Receivables.ReceiptService>();
        services.AddScoped<TexasPortal.Application.Sales.Receivables.IApprovalService, TexasPortal.Application.Sales.Receivables.ApprovalService>();
        services.AddScoped<TexasPortal.Application.Sales.Receivables.IStatementService, TexasPortal.Application.Sales.Receivables.StatementService>();
        services.AddScoped<TexasPortal.Application.Sales.Receivables.IReportingService, TexasPortal.Application.Sales.Receivables.ReportingService>();

        services.AddScoped<TexasPortal.Domain.Services.IPaymentAllocationEngine, TexasPortal.Domain.Services.PaymentAllocationEngine>();
        services.AddScoped<TexasPortal.Application.Sales.Accounts.ICustomerAccountQueryService, TexasPortal.Application.Sales.Accounts.CustomerAccountQueryService>();
        services.AddScoped<TexasPortal.Application.Sales.Accounts.ICustomerAccountCommandService, TexasPortal.Application.Sales.Accounts.CustomerAccountCommandService>();
        services.AddScoped<TexasPortal.Application.Sales.Accounts.ICustomerAccountService, TexasPortal.Application.Sales.Accounts.CustomerAccountCommandService>();
        services.AddScoped<TexasPortal.Application.Sales.Accounts.ICustomerAccountProjectionService, TexasPortal.Application.Sales.Accounts.CustomerAccountProjectionService>();

        services.AddScoped<TexasPortal.Application.Sales.Receipts.Approval.IAutomaticReceiptAllocationService, TexasPortal.Application.Sales.Receipts.Approval.AutomaticReceiptAllocationService>();
        services.AddScoped<TexasPortal.Application.Sales.Receipts.Approval.ReceiptApprovalOrchestrator>();

        services.AddScoped<CreateOtherServiceBookingHandler>();
        services.AddScoped<CreateHotelBookingHandler>();
        services.AddScoped<CreateFlightBookingHandler>();
        services.AddScoped<CreateVisaBookingHandler>();
        services.AddScoped<CreateVfsAppointmentHandler>();
        services.AddScoped<CreateHolidayPackageHandler>();
        services.AddScoped<CreateTransportationHandler>();
        services.AddScoped<TexasPortal.Application.Sales.Quotations.CreateQuotation.CreateQuotationHandler>();
        services.AddScoped<TexasPortal.Application.Sales.Itineraries.ItineraryService>();
        services.AddScoped<CreateHeadHandler>();
        services.AddScoped<UpdateHeadHandler>();
        services.AddScoped<CreateLeadHandler>();
        services.AddScoped<UpdateLeadHandler>();
        services.AddScoped<ArchiveLeadHandler>();
        services.AddScoped<TexasPortal.Application.Sales.Leads.LeadCrmService>();
        services.AddScoped<CreateReceiptHandler>();
        services.AddScoped<UpdateReceiptStatusHandler>();
        services.AddScoped<ResolveDisputeHandler>();
        services.AddScoped<CreateDisputeHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<CreateUserHandler>();

        // Invoice & Document Framework Services
        services.Configure<TexasPortal.Application.Common.Options.InvoiceOptions>(configuration.GetSection(TexasPortal.Application.Common.Options.InvoiceOptions.SectionName));
        services.Configure<TexasPortal.Application.Features.Documents.Models.DocumentOptions>(configuration.GetSection("DocumentOptions"));

        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.VisaInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.FlightInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.HotelInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.HolidayInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.TransportInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.VfsInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.OtherServiceInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Builders.IInvoiceBuilder, TexasPortal.Application.Features.Invoices.Builders.ReceiptInvoiceBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Factory.IInvoiceBuilderFactory, TexasPortal.Application.Features.Invoices.Factory.InvoiceBuilderFactory>();
        services.AddScoped<TexasPortal.Application.Features.Invoices.Services.IInvoicePdfService, TexasPortal.Infrastructure.Pdf.InvoicePdfService>();

        // Centralized Enterprise Document Framework
        services.AddScoped<TexasPortal.Application.Features.Documents.Builders.IDocumentBuilder, TexasPortal.Application.Features.Documents.Builders.InvoiceDocumentBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Documents.Builders.IDocumentBuilder, TexasPortal.Application.Features.Documents.Builders.ListReportDocumentBuilder>();
        services.AddScoped<TexasPortal.Application.Features.Documents.Factory.IDocumentBuilderFactory, TexasPortal.Application.Features.Documents.Factory.DocumentBuilderFactory>();
        services.AddScoped<TexasPortal.Application.Features.Documents.Services.IDocumentPdfService, TexasPortal.Infrastructure.Pdf.DocumentPdfService>();

        // Private per-user Email Integration (Google OAuth + IMAP/SMTP)
        services.AddSingleton<TexasPortal.Application.Sales.Email.IEmailCredentialProtector, TexasPortal.Infrastructure.Services.Email.AesEmailCredentialProtector>();
        services.AddScoped<TexasPortal.Infrastructure.Services.Email.GmailApiEmailClient>();
        services.AddScoped<TexasPortal.Infrastructure.Services.Email.ImapSmtpEmailClient>();
        services.AddScoped<TexasPortal.Application.Sales.Email.IEmailService, TexasPortal.Infrastructure.Services.Email.EmailService>();
        services.AddScoped<TexasPortal.Application.Sales.Email.IAiEmailDraftService, TexasPortal.Infrastructure.Services.Email.OllamaEmailDraftService>();

        // Passport OCR integration (Gemini 3.5 Flash Lite Vision primary, optional HTTP sidecar fallback)
        services.AddHttpClient(TexasPortal.Infrastructure.Services.Ocr.GeminiPassportOcrService.HttpClientName);
        services.AddScoped<TexasPortal.Infrastructure.Services.Ocr.GeminiPassportOcrService>();
        services.AddScoped<TexasPortal.Infrastructure.Services.Ocr.HttpPassportOcrService>();
        services.AddScoped<TexasPortal.Application.Sales.Ocr.IPassportOcrService, TexasPortal.Infrastructure.Services.Ocr.RoutingPassportOcrService>();

        return services;
    }

    public static string ResolveVisaSelfServiceReadOnlyConnectionString(IConfiguration configuration)
    {
        var strictMode = bool.TryParse(configuration["VisaSelfService:ReadOnlyDatabase:StrictReadOnlyMode"], out var parsed) && parsed;
        var readOnlyConn = configuration.GetConnectionString("VisaSelfServiceReadOnlyConnection");
        if (string.IsNullOrWhiteSpace(readOnlyConn))
        {
            readOnlyConn = configuration["VisaSelfService:ReadOnlyDatabase:ConnectionString"];
        }

        var writableConn = configuration.GetConnectionString("DefaultConnection")
            ?? "Server=db67449.public.databaseasp.net; Database=db67449; User Id=db67449; Password=n#7YD2o%5?Qy; Encrypt=True; TrustServerCertificate=True; MultipleActiveResultSets=True;";

        if (strictMode)
        {
            if (string.IsNullOrWhiteSpace(readOnlyConn))
            {
                throw new System.InvalidOperationException(
                    "VisaSelfService:ReadOnlyDatabase:StrictReadOnlyMode is enabled, but no dedicated read-only connection string (ConnectionStrings:VisaSelfServiceReadOnlyConnection) is configured. Refusing to fall back to writable DefaultConnection.");
            }

            if (string.Equals(readOnlyConn.Trim(), writableConn.Trim(), System.StringComparison.OrdinalIgnoreCase))
            {
                throw new System.InvalidOperationException(
                    "VisaSelfService:ReadOnlyDatabase:StrictReadOnlyMode is enabled, and VisaSelfServiceReadOnlyConnection matches writable DefaultConnection.");
            }

            return readOnlyConn;
        }

        return string.IsNullOrWhiteSpace(readOnlyConn) ? writableConn : readOnlyConn;
    }
}

