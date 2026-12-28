using System;
using System.Collections.Generic;

namespace TexasPortal.Contracts.Documents;

public sealed record QuotationPdfItemRequest(
    string ServiceType,
    string Description,
    int Quantity,
    decimal UnitPrice,
    decimal TotalAmount,
    decimal? DiscountAmount = null,
    string? DiscountLabel = null,
    decimal? VatPercent = null
);

public sealed record QuotationPdfRequest(
    string? QuotationNo,
    DateTime? QuotationDate,
    DateTime? ValidUntil,
    string ClientType,
    long? HeadId,
    string CustomerName,
    string? CustomerContact,
    string? CustomerEmail,
    string? SalesmanName,
    string? RemarksNote,
    List<QuotationPdfItemRequest> Items,
    string? AmountInWords = null,
    string? TermsAndConditions = null,
    decimal? SubTotal = null,
    decimal? TotalDiscount = null,
    decimal? VatAmount = null,
    decimal? YouSaved = null,
    string? PayToBankName = null,
    string? PayToAccountNo = null,
    string? PayToAccountHolder = null,
    bool RequiresAuthorizedSignatory = false
);
