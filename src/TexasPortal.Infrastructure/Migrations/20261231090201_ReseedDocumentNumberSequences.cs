using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReseedDocumentNumberSequences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DECLARE @targets TABLE (
                    SeqName NVARCHAR(128) NOT NULL,
                    TableName NVARCHAR(128) NOT NULL,
                    ColName NVARCHAR(128) NOT NULL,
                    Prefix NVARCHAR(30) NOT NULL
                );

                INSERT INTO @targets (SeqName, TableName, ColName, Prefix) VALUES
                    ('Seq_SalesVisaDocumentNo', 'sales_visa_applications', 'document_number', 'TXSVISA'),
                    ('Seq_FlightDocumentNo', 'flight_bookings', 'document_number', 'TXSFLT'),
                    ('Seq_HotelDocumentNo', 'hotel_bookings', 'document_number', 'TXSHOTL'),
                    ('Seq_HolidayDocumentNo', 'holiday_packages', 'document_number', 'TXSHOL'),
                    ('Seq_TransportDocumentNo', 'transportations', 'document_number', 'TXSTRANS'),
                    ('Seq_VfsDocumentNo', 'vfs_appointments', 'document_number', 'TXSVFS'),
                    ('Seq_OtherServiceDocumentNo', 'other_services', 'document_number', 'TXSOTHR'),
                    ('Seq_ReceiptDocumentNo', 'receipts', 'document_number', 'TXSRCPT'),
                    ('Seq_DepositDocumentNo', 'deposits', 'document_number', 'TXSDEP'),
                    ('Seq_DisputeDocumentNo', 'disputes', 'document_number', 'TXSDISP'),
                    ('QuotationSequence', 'quotations', 'DocumentNumber', 'TXSQT'),
                    ('ItinerarySequence', 'itineraries', 'DocumentNumber', 'TXSITN');

                DECLARE @seq NVARCHAR(128), @tbl NVARCHAR(128), @col NVARCHAR(128), @pfx NVARCHAR(30);
                DECLARE @sql NVARCHAR(MAX);
                DECLARE @maxDoc BIGINT, @curSeq BIGINT, @nextVal BIGINT;

                DECLARE cur CURSOR LOCAL FAST_FORWARD FOR
                    SELECT SeqName, TableName, ColName, Prefix FROM @targets;
                OPEN cur;
                FETCH NEXT FROM cur INTO @seq, @tbl, @col, @pfx;

                WHILE @@FETCH_STATUS = 0
                BEGIN
                    SET @maxDoc = 0;

                    IF OBJECT_ID('dbo.' + @tbl, 'U') IS NOT NULL
                       AND COL_LENGTH('dbo.' + @tbl, @col) IS NOT NULL
                    BEGIN
                        SET @sql = N'
                            SELECT @outMax = ISNULL(MAX(TRY_CAST(SUBSTRING(' + QUOTENAME(@col) + N', LEN(@pPrefix) + 1, 20) AS BIGINT)), 0)
                            FROM dbo.' + QUOTENAME(@tbl) + N'
                            WHERE ' + QUOTENAME(@col) + N' LIKE @pPrefix + N''[0-9]%''
                              AND ' + QUOTENAME(@col) + N' NOT LIKE @pPrefix + N''%[^0-9]%'';';
                        EXEC sp_executesql @sql, N'@pPrefix NVARCHAR(30), @outMax BIGINT OUTPUT', @pPrefix = @pfx, @outMax = @maxDoc OUTPUT;
                    END

                    SET @curSeq = 0;
                    SELECT @curSeq = CAST(current_value AS BIGINT)
                    FROM sys.sequences
                    WHERE name = @seq;

                    SET @nextVal = 1000000;
                    IF @maxDoc >= @nextVal SET @nextVal = @maxDoc + 1;
                    IF @curSeq >= @nextVal SET @nextVal = @curSeq + 1;

                    IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = @seq)
                    BEGIN
                        SET @sql = N'CREATE SEQUENCE dbo.' + QUOTENAME(@seq) + N' START WITH ' + CAST(@nextVal AS NVARCHAR(30)) + N' INCREMENT BY 1;';
                        EXEC(@sql);
                    END
                    ELSE
                    BEGIN
                        SET @sql = N'ALTER SEQUENCE dbo.' + QUOTENAME(@seq) + N' RESTART WITH ' + CAST(@nextVal AS NVARCHAR(30)) + N';';
                        EXEC(@sql);
                    END

                    FETCH NEXT FROM cur INTO @seq, @tbl, @col, @pfx;
                END

                CLOSE cur;
                DEALLOCATE cur;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
