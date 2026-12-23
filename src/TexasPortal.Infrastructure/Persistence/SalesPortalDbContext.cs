using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Application.Persistence;
using TexasPortal.Domain.Entities;

namespace TexasPortal.Infrastructure.Persistence;

public class SalesPortalDbContext : DbContext, ISalesPortalDbContext
{
    public SalesPortalDbContext(DbContextOptions<SalesPortalDbContext> options) : base(options)
    {
    }

    protected SalesPortalDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<User> UsersDbSet { get; set; } = null!;
    public DbSet<Head> HeadsDbSet { get; set; } = null!;
    public DbSet<HeadLedger> HeadLedgersDbSet { get; set; } = null!;
    public DbSet<Receipt> ReceiptsDbSet { get; set; } = null!;
    public DbSet<FlightBooking> FlightBookingsDbSet { get; set; } = null!;
    public DbSet<FlightPassenger> FlightPassengersDbSet { get; set; } = null!;
    public DbSet<HotelBooking> HotelBookingsDbSet { get; set; } = null!;
    public DbSet<HotelGuest> HotelGuestsDbSet { get; set; } = null!;
    public DbSet<TransportPassenger> TransportPassengersDbSet { get; set; } = null!;
    public DbSet<VfsApplicant> VfsApplicantsDbSet { get; set; } = null!;
    public DbSet<HolidayPassenger> HolidayPassengersDbSet { get; set; } = null!;
    public DbSet<OtherServiceApplicant> OtherServiceApplicantsDbSet { get; set; } = null!;
    public DbSet<OtherServiceDocument> OtherServiceDocumentsDbSet { get; set; } = null!;
    public DbSet<SalesVisaApplication> SalesVisaApplicationsDbSet { get; set; } = null!;
    public DbSet<SalesVisaApplicant> SalesVisaApplicantsDbSet { get; set; } = null!;
    public DbSet<VfsAppointment> VfsAppointmentsDbSet { get; set; } = null!;
    public DbSet<HolidayPackage> HolidayPackagesDbSet { get; set; } = null!;
    public DbSet<Transportation> TransportationsDbSet { get; set; } = null!;
    public DbSet<OtherService> OtherServicesDbSet { get; set; } = null!;
    public DbSet<CashInHand> CashInHandsDbSet { get; set; } = null!;
    public DbSet<Deposit> DepositsDbSet { get; set; } = null!;
    public DbSet<StaffMonthlyRecord> StaffMonthlyRecordsDbSet { get; set; } = null!;
    public DbSet<Lead> LeadsDbSet { get; set; } = null!;
    public DbSet<LeadActivity> LeadActivitiesDbSet { get; set; } = null!;
    public DbSet<Dispute> DisputesDbSet { get; set; } = null!;
    public DbSet<SalesVisaGovtFee> SalesVisaGovtFeesDbSet { get; set; } = null!;
    public DbSet<VfsAppointmentGovtFee> VfsAppointmentGovtFeesDbSet { get; set; } = null!;
    public DbSet<HolidayPackageGovtFee> HolidayPackageGovtFeesDbSet { get; set; } = null!;
    public DbSet<GovtFeePaymentLink> GovtFeePaymentLinksDbSet { get; set; } = null!;
    public DbSet<HolidayPackageDocument> HolidayPackageDocumentsDbSet { get; set; } = null!;
    public DbSet<Notification> NotificationsDbSet { get; set; } = null!;
    public DbSet<IdempotencyRecord> IdempotencyRecordsDbSet { get; set; } = null!;

    // ISalesPortalDbContext query mappings (returns tracked DbSets directly for application-level flexibility)
    DbSet<User> ISalesPortalDbContext.Users => UsersDbSet;
    DbSet<Head> ISalesPortalDbContext.Heads => HeadsDbSet;
    DbSet<HeadLedger> ISalesPortalDbContext.HeadLedgers => HeadLedgersDbSet;
    DbSet<Receipt> ISalesPortalDbContext.Receipts => ReceiptsDbSet;
    DbSet<FlightBooking> ISalesPortalDbContext.FlightBookings => FlightBookingsDbSet;
    DbSet<FlightPassenger> ISalesPortalDbContext.FlightPassengers => FlightPassengersDbSet;
    DbSet<HotelBooking> ISalesPortalDbContext.HotelBookings => HotelBookingsDbSet;
    DbSet<HotelGuest> ISalesPortalDbContext.HotelGuests => HotelGuestsDbSet;
    DbSet<TransportPassenger> ISalesPortalDbContext.TransportPassengers => TransportPassengersDbSet;
    DbSet<VfsApplicant> ISalesPortalDbContext.VfsApplicants => VfsApplicantsDbSet;
    DbSet<HolidayPassenger> ISalesPortalDbContext.HolidayPassengers => HolidayPassengersDbSet;
    DbSet<OtherServiceApplicant> ISalesPortalDbContext.OtherServiceApplicants => OtherServiceApplicantsDbSet;
    DbSet<OtherServiceDocument> ISalesPortalDbContext.OtherServiceDocuments => OtherServiceDocumentsDbSet;
    DbSet<SalesVisaApplication> ISalesPortalDbContext.SalesVisaApplications => SalesVisaApplicationsDbSet;
    DbSet<SalesVisaApplicant> ISalesPortalDbContext.SalesVisaApplicants => SalesVisaApplicantsDbSet;
    DbSet<VfsAppointment> ISalesPortalDbContext.VfsAppointments => VfsAppointmentsDbSet;
    DbSet<HolidayPackage> ISalesPortalDbContext.HolidayPackages => HolidayPackagesDbSet;
    DbSet<Transportation> ISalesPortalDbContext.Transportations => TransportationsDbSet;
    DbSet<OtherService> ISalesPortalDbContext.OtherServices => OtherServicesDbSet;
    DbSet<CashInHand> ISalesPortalDbContext.CashInHands => CashInHandsDbSet;
    DbSet<Deposit> ISalesPortalDbContext.Deposits => DepositsDbSet;
    DbSet<StaffMonthlyRecord> ISalesPortalDbContext.StaffMonthlyRecords => StaffMonthlyRecordsDbSet;
    DbSet<Lead> ISalesPortalDbContext.Leads => LeadsDbSet;
    DbSet<LeadActivity> ISalesPortalDbContext.LeadActivities => LeadActivitiesDbSet;
    DbSet<Dispute> ISalesPortalDbContext.Disputes => DisputesDbSet;
    DbSet<SalesVisaGovtFee> ISalesPortalDbContext.SalesVisaGovtFees => SalesVisaGovtFeesDbSet;
    DbSet<VfsAppointmentGovtFee> ISalesPortalDbContext.VfsAppointmentGovtFees => VfsAppointmentGovtFeesDbSet;
    DbSet<HolidayPackageGovtFee> ISalesPortalDbContext.HolidayPackageGovtFees => HolidayPackageGovtFeesDbSet;
    DbSet<GovtFeePaymentLink> ISalesPortalDbContext.GovtFeePaymentLinks => GovtFeePaymentLinksDbSet;
    DbSet<HolidayPackageDocument> ISalesPortalDbContext.HolidayPackageDocuments => HolidayPackageDocumentsDbSet;
    DbSet<Notification> ISalesPortalDbContext.Notifications => NotificationsDbSet;
    DbSet<IdempotencyRecord> ISalesPortalDbContext.IdempotencyRecords => IdempotencyRecordsDbSet;
    public DbSet<OutboxMessage> OutboxMessagesDbSet { get; set; } = null!;
    public DbSet<OutboxMessage> OutboxMessages => OutboxMessagesDbSet;

    public DbSet<CreditReceivable> CreditReceivablesDbSet { get; set; } = null!;
    public DbSet<CreditReceivable> CreditReceivables => CreditReceivablesDbSet;

    public DbSet<ReceivableTransaction> ReceivableTransactionsDbSet { get; set; } = null!;
    public DbSet<ReceivableTransaction> ReceivableTransactions => ReceivableTransactionsDbSet;

    public DbSet<CollectionBatch> CollectionBatchesDbSet { get; set; } = null!;
    public DbSet<CollectionBatch> CollectionBatches => CollectionBatchesDbSet;

    public DbSet<ReceiptAllocation> ReceiptAllocationsDbSet { get; set; } = null!;
    public DbSet<ReceiptAllocation> ReceiptAllocations => ReceiptAllocationsDbSet;

    public DbSet<ReceivablePayment> ReceivablePaymentsDbSet { get; set; } = null!;
    public DbSet<ReceivablePayment> ReceivablePayments => ReceivablePaymentsDbSet;

    public DbSet<CreditPolicy> CreditPoliciesDbSet { get; set; } = null!;
    public DbSet<CreditPolicy> CreditPolicies => CreditPoliciesDbSet;

    public DbSet<CreditNote> CreditNotesDbSet { get; set; } = null!;
    public DbSet<CreditNote> CreditNotes => CreditNotesDbSet;

    public DbSet<BadDebtWriteOff> BadDebtWriteOffsDbSet { get; set; } = null!;
    public DbSet<BadDebtWriteOff> BadDebtWriteOffs => BadDebtWriteOffsDbSet;

    public DbSet<BalanceTransaction> BalanceTransactionsDbSet { get; set; } = null!;
    public DbSet<BalanceTransaction> BalanceTransactions => BalanceTransactionsDbSet;

    public DbSet<CustomerAccountTransaction> CustomerAccountTransactionsDbSet { get; set; } = null!;
    public DbSet<CustomerAccountTransaction> CustomerAccountTransactions => CustomerAccountTransactionsDbSet;

    public DbSet<SalesmanProfitRecord> SalesmanProfitRecordsDbSet { get; set; } = null!;
    public DbSet<SalesmanProfitRecord> SalesmanProfitRecords => SalesmanProfitRecordsDbSet;

    public DbSet<SalesmanProfitAdjustment> SalesmanProfitAdjustmentsDbSet { get; set; } = null!;
    public DbSet<SalesmanProfitAdjustment> SalesmanProfitAdjustments => SalesmanProfitAdjustmentsDbSet;

    public DbSet<Quotation> QuotationsDbSet { get; set; } = null!;
    public DbSet<Quotation> Quotations => QuotationsDbSet;

    public DbSet<QuotationItem> QuotationItemsDbSet { get; set; } = null!;
    public DbSet<QuotationItem> QuotationItems => QuotationItemsDbSet;

    public DbSet<Itinerary> ItinerariesDbSet { get; set; } = null!;
    public DbSet<Itinerary> Itineraries => ItinerariesDbSet;

    public DbSet<ItineraryDay> ItineraryDaysDbSet { get; set; } = null!;
    public DbSet<ItineraryDay> ItineraryDays => ItineraryDaysDbSet;

    public DbSet<ItineraryActivity> ItineraryActivitiesDbSet { get; set; } = null!;
    public DbSet<ItineraryActivity> ItineraryActivities => ItineraryActivitiesDbSet;

    public DbSet<UserEmailAccount> UserEmailAccountsDbSet { get; set; } = null!;
    public DbSet<UserEmailAccount> UserEmailAccounts => UserEmailAccountsDbSet;

    public DbSet<UserEmailSignature> UserEmailSignaturesDbSet { get; set; } = null!;
    public DbSet<UserEmailSignature> UserEmailSignatures => UserEmailSignaturesDbSet;

    public DbSet<NotificationEmailLog> NotificationEmailLogsDbSet { get; set; } = null!;
    public DbSet<NotificationEmailLog> NotificationEmailLogs => NotificationEmailLogsDbSet;

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return base.SaveChangesAsync(cancellationToken);
    }

    public Task<int> ExecuteSqlRawAsync(string sql, object[] parameters, CancellationToken cancellationToken = default)
    {
        return Database.ExecuteSqlRawAsync(sql, parameters, cancellationToken);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ConfigureWarnings(warnings =>
            warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SalesPortalDbContext).Assembly);
        modelBuilder.Entity<OutboxMessage>().ToTable("OutboxMessages");
        modelBuilder.Entity<CreditReceivable>().ToTable("CreditReceivables");
        modelBuilder.Entity<ReceivableTransaction>().ToTable("ReceivableTransactions");
        modelBuilder.Entity<CollectionBatch>().ToTable("CollectionBatches");
        modelBuilder.Entity<ReceiptAllocation>().ToTable("ReceiptAllocations");
        modelBuilder.Entity<ReceivablePayment>().ToTable("ReceivablePayments");
        modelBuilder.Entity<CreditPolicy>().ToTable("CreditPolicies");
        modelBuilder.Entity<CreditNote>().ToTable("CreditNotes");
        modelBuilder.Entity<BadDebtWriteOff>().ToTable("BadDebtWriteOffs");
        modelBuilder.Entity<BalanceTransaction>(entity =>
        {
            entity.ToTable("BalanceTransactions");
            entity.Property(e => e.Amount).HasPrecision(15, 3);
            entity.HasIndex(e => e.HeadId);
            entity.HasIndex(e => e.CorrelationId);
        });
        modelBuilder.Entity<CustomerAccountTransaction>(entity =>
        {
            entity.ToTable("CustomerAccountTransactions");
            entity.Property(e => e.Amount).HasPrecision(15, 3);
            entity.HasIndex(e => e.HeadId);
            entity.HasIndex(e => e.CorrelationId);
        });
        modelBuilder.Entity<Quotation>(entity =>
        {
            entity.ToTable("quotations");
            entity.Property(e => e.TotalAmount).HasPrecision(15, 3);
            entity.HasMany(e => e.Items)
                  .WithOne(i => i.Quotation)
                  .HasForeignKey(i => i.QuotationId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<QuotationItem>(entity =>
        {
            entity.ToTable("quotation_items");
            entity.Property(e => e.UnitPrice).HasPrecision(15, 3);
            entity.Property(e => e.TotalAmount).HasPrecision(15, 3);
        });
        modelBuilder.Entity<Itinerary>(entity =>
        {
            entity.ToTable("itineraries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.DocumentNumber).HasMaxLength(64).IsRequired();
            entity.HasIndex(e => e.DocumentNumber).IsUnique().HasDatabaseName("IX_Itineraries_DocumentNumber");
            entity.Property(e => e.ClientType).HasMaxLength(32).IsRequired();
            entity.Property(e => e.ClientName).HasMaxLength(255).IsRequired();
            entity.Property(e => e.ClientContact).HasMaxLength(64);
            entity.Property(e => e.ClientEmail).HasMaxLength(255);
            entity.Property(e => e.Title).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Destinations).HasMaxLength(500);
            entity.Property(e => e.BannerImageUrl).HasMaxLength(500);
            entity.Property(e => e.TravelType).HasMaxLength(64);
            entity.Property(e => e.HotelCategory).HasMaxLength(64);
            entity.Property(e => e.Currency).HasMaxLength(16).IsRequired();
            entity.Property(e => e.PricePerPerson).HasPrecision(15, 3);
            entity.Property(e => e.TotalEstimatedPrice).HasPrecision(15, 3);
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.TemplateName).HasMaxLength(255);
            entity.HasIndex(e => new { e.UserId, e.DeletedAt }).HasDatabaseName("IX_Itineraries_UserId_DeletedAt");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_Itineraries_Status");
            entity.HasIndex(e => e.IsTemplate).HasDatabaseName("IX_Itineraries_IsTemplate");
            entity.HasOne(e => e.User)
                  .WithMany()
                  .HasForeignKey(e => e.UserId)
                  .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.Head)
                  .WithMany()
                  .HasForeignKey(e => e.HeadId)
                  .OnDelete(DeleteBehavior.NoAction);
            entity.HasMany(e => e.Days)
                  .WithOne(d => d.Itinerary)
                  .HasForeignKey(d => d.ItineraryId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ItineraryDay>(entity =>
        {
            entity.ToTable("itinerary_days");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(255).IsRequired();
            entity.Property(e => e.City).HasMaxLength(128);
            entity.Property(e => e.AccommodationName).HasMaxLength(255);
            entity.Property(e => e.RoomType).HasMaxLength(128);
            entity.Property(e => e.MealPlan).HasMaxLength(32);
            entity.Property(e => e.TransportSummary).HasMaxLength(255);
            entity.Property(e => e.ImageUrl).HasMaxLength(500);
            entity.HasIndex(e => new { e.ItineraryId, e.DayNumber }).HasDatabaseName("IX_ItineraryDays_ItineraryId_DayNumber");
            entity.HasMany(e => e.Activities)
                  .WithOne(a => a.ItineraryDay)
                  .HasForeignKey(a => a.ItineraryDayId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ItineraryActivity>(entity =>
        {
            entity.ToTable("itinerary_activities");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TimeSlot).HasMaxLength(64);
            entity.Property(e => e.Category).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Title).HasMaxLength(255).IsRequired();
            entity.Property(e => e.Location).HasMaxLength(255);
            entity.Property(e => e.RefDetails).HasMaxLength(255);
            entity.HasIndex(e => new { e.ItineraryDayId, e.SortOrder }).HasDatabaseName("IX_ItineraryActivities_DayId_SortOrder");
        });

        // Ignore Head.Balance C# alias property in EF Core so only Head.Wallet is mapped to 'Wallet' DB column
        modelBuilder.Entity<Head>()
            .Ignore(h => h.Balance);

        // ── Optimistic Concurrency ──────────────────────────────────────────────
        modelBuilder.Entity<Receipt>()
            .Property(r => r.RowVersion)
            .IsRowVersion()
            .IsRequired(false);

        modelBuilder.Entity<CreditReceivable>()
            .Property(r => r.RowVersion)
            .IsRowVersion()
            .IsRequired(false);

        // ── ReceiptType stored as int ───────────────────────────────────────────
        modelBuilder.Entity<Receipt>()
            .Property(r => r.ReceiptType)
            .HasConversion<int>()
            .HasDefaultValue(TexasPortal.Domain.Enums.ReceiptType.General);

        modelBuilder.Entity<Receipt>()
            .HasIndex(r => r.ExternalReference)
            .IsUnique()
            .HasFilter("[ExternalReference] IS NOT NULL")
            .HasDatabaseName("IX_Receipts_ExternalReference");

        // ── Idempotent Ledger: unique filtered index on CorrelationId ───────────
        modelBuilder.Entity<ReceivableTransaction>()
            .HasIndex(t => t.CorrelationId)
            .IsUnique()
            .HasFilter("[CorrelationId] IS NOT NULL")
            .HasDatabaseName("IX_ReceivableTransaction_CorrelationId");

        modelBuilder.Entity<UserEmailAccount>(entity =>
        {
            entity.ToTable("user_email_accounts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Provider).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Preset).HasMaxLength(32).IsRequired();
            entity.Property(e => e.EmailAddress).HasMaxLength(255).IsRequired();
            entity.Property(e => e.DisplayName).HasMaxLength(255);
            entity.Property(e => e.ImapHost).HasMaxLength(255);
            entity.Property(e => e.SmtpHost).HasMaxLength(255);
            entity.HasIndex(e => new { e.UserId, e.EmailAddress })
                  .IsUnique()
                  .HasDatabaseName("IX_UserEmailAccounts_UserId_EmailAddress");
            entity.HasOne(e => e.User)
                  .WithMany()
                  .HasForeignKey(e => e.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserEmailSignature>(entity =>
        {
            entity.ToTable("user_email_signatures");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(120).IsRequired();
            entity.Property(e => e.HtmlBody).IsRequired();
            entity.HasIndex(e => e.UserId)
                  .HasDatabaseName("IX_UserEmailSignatures_UserId");
            entity.HasOne(e => e.User)
                  .WithMany()
                  .HasForeignKey(e => e.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.EmailAccount)
                  .WithMany()
                  .HasForeignKey(e => e.UserEmailAccountId)
                  .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<NotificationEmailLog>(entity =>
        {
            entity.ToTable("notification_email_logs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.NotificationId).HasColumnName("notification_id").HasMaxLength(64);
            entity.Property(e => e.ServiceType).HasColumnName("service_type").HasMaxLength(64).IsRequired();
            entity.Property(e => e.ServiceId).HasColumnName("service_id");
            entity.Property(e => e.DocumentNumber).HasColumnName("document_number").HasMaxLength(64);
            entity.Property(e => e.ApplicantNames).HasColumnName("applicant_names").HasMaxLength(500);
            entity.Property(e => e.TriggerEvent).HasColumnName("trigger_event").HasMaxLength(64).IsRequired();
            entity.Property(e => e.RecipientType).HasColumnName("recipient_type").HasMaxLength(32).IsRequired();
            entity.Property(e => e.RecipientName).HasColumnName("recipient_name").HasMaxLength(255);
            entity.Property(e => e.RecipientEmail).HasColumnName("recipient_email").HasMaxLength(255);
            entity.Property(e => e.Subject).HasColumnName("subject").HasMaxLength(500).IsRequired();
            entity.Property(e => e.BodyHtml).HasColumnName("body_html");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message").HasMaxLength(1000);
            entity.Property(e => e.SentAt).HasColumnName("sent_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

            entity.HasIndex(e => new { e.ServiceType, e.ServiceId })
                  .HasDatabaseName("IX_NotificationEmailLogs_ServiceType_ServiceId");
            entity.HasIndex(e => e.DocumentNumber)
                  .HasDatabaseName("IX_NotificationEmailLogs_DocumentNumber");
            entity.HasIndex(e => e.Status)
                  .HasDatabaseName("IX_NotificationEmailLogs_Status");
            entity.HasIndex(e => e.CreatedAt)
                  .HasDatabaseName("IX_NotificationEmailLogs_CreatedAt");
        });

        base.OnModelCreating(modelBuilder);
    }
}
