using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ExcelDataReader;
using Microsoft.Extensions.Logging;
using Soenneker.Runners.ZipCode.Utils.Abstract;
using Soenneker.Utils.File.Abstract;
using Soenneker.Utils.Path.Abstract;

namespace Soenneker.Runners.ZipCode.Utils;

/// <inheritdoc cref="IExcelFileReaderUtil" />
public sealed class ExcelFileReaderUtil : IExcelFileReaderUtil
{
    private readonly ILogger<ExcelFileReaderUtil> _logger;
    private readonly IFileUtil _fileUtil;
    private readonly IPathUtil _pathUtil;

    public ExcelFileReaderUtil(ILogger<ExcelFileReaderUtil> logger, IFileUtil fileUtil, IPathUtil pathUtil)
    {
        _logger = logger;
        _fileUtil = fileUtil;
        _pathUtil = pathUtil;

        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }
    
    public async ValueTask<string> CreateZipCodesFromXls(string path, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Retrieving unique Zip codes from XLS...");

        await using FileStream stream = _fileUtil.OpenRead(path, log: false);
        using IExcelDataReader reader = ExcelReaderFactory.CreateReader(stream);
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Name is not ("ZIP_DETAIL" or "ZIP_Locale") || !reader.Read())
                continue;

            int zipColumn = -1;
            for (int column = 0; column < reader.FieldCount; column++)
            {
                if (reader.GetValue(column)?.ToString()?.Trim() == "DELIVERY ZIPCODE")
                {
                    zipColumn = column;
                    break;
                }
            }

            if (zipColumn < 0)
                throw new InvalidDataException("The USPS workbook is missing the DELIVERY ZIPCODE column.");

            // Bound the initial allocation by the five-digit ZIP space, even for oversized sheet dimensions.
            int capacity = Math.Clamp(reader.RowCount - 1, 0, 100_000);
            var result = new HashSet<string>(capacity, StringComparer.Ordinal);
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? deliveryZip = reader.GetValue(zipColumn)?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(deliveryZip))
                    result.Add(deliveryZip.PadLeft(5, '0'));
            }

            _logger.LogDebug("Completed parsing Zip codes");
            string linesPath = await _pathUtil.GetRandomTempFilePath("txt", cancellationToken);
            await _fileUtil.WriteAllLines(linesPath, result, true, cancellationToken);
            return linesPath;
        } while (reader.NextResult());

        throw new Exception("Unable to parse data file, address immediately");
    }
}
