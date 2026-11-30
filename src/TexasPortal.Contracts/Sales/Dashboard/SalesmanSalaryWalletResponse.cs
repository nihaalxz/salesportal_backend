using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Sales.Dashboard;

public sealed record SalesmanSalaryWalletResponse(
    bool HasProfile,
    SalesmanSalaryProfileSummaryResponse? Profile,
    List<SalesmanSalaryWalletTransactionResponse> Transactions
);

public sealed record SalesmanSalaryProfileSummaryResponse(
    long SalaryProfileId,
    string PortalType,
    long PortalUserId,
    string EmployeeName,
    string EmployeeEmail,
    string EmployeeCode,
    decimal BasicSalary,
    decimal DefaultMonthlyIncentive,
    string Currency,
    decimal Wallet,
    string WalletStatus,
    DateTime EffectiveFrom,
    string Status,
    int? LastAccruedMonth,
    int? LastAccruedYear,
    DateTime? LastTransactionAt,
    string? Designation = null
);

public sealed record SalesmanSalaryWalletTransactionResponse(
    long Id,
    long SalaryProfileId,
    string TransactionType,
    decimal Amount,
    decimal BalanceBefore,
    decimal BalanceAfter,
    int? PayrollMonth,
    int? PayrollYear,
    long? SalaryPaymentId,
    long? FinancialTransactionId,
    string Description,
    string? Remarks,
    long CreatedBy,
    DateTime CreatedAt
);
