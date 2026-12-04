using System.Threading;
using System.Threading.Tasks;
using TexasPortal.Contracts.Sales.Ocr;

namespace TexasPortal.Application.Sales.Ocr;

public interface IPassportOcrService
{
    Task<PassportOcrStatusResponse> GetStatusAsync(CancellationToken ct = default);
    Task<PassportOcrResultDto> ExtractPassportAsync(byte[] fileBytes, string fileName, string? contentType, CancellationToken ct = default);
}
