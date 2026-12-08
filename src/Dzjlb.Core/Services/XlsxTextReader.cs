using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace Dzjlb.Core.Services;

/// <summary>
/// 把 Excel 报表拍平成「一行一条记录，单元格用制表符分隔」的文本。
///
/// 为什么拍平成文本而不是引入"网格抽取器"：提取引擎的整套约定就是
/// 「只吃文本、规则是人能读的正则」（见 <see cref="ExtractionEngine"/>）。
/// 为了 Excel 单独开一条并行的数据模型，会让两类规则的行为再也无法互相参照，
/// 而报表类 xlsx（仪器导出的 Report 表）本来就是规整的二维表，拍平损失的信息很少。
///
/// 拍平后一行形如：
/// <code>
/// Plate 1	A6	20250903P UF/DF pool 0h	Sample Group	0	216.581	141.556	141.048
/// </code>
/// 规则里用 <c>\t</c> 分隔即可，与 PDF 规则同一套 tableRows 语义。
/// </summary>
public static class XlsxTextReader
{
    /// <summary>优先读这张表：仪器报表的工作表名通常是 Report；找不到就用第一张。</summary>
    private const string PreferredSheetName = "Report";

    /// <summary>数字统一用不带千分位的不变文化格式，避免规则被本地化设置左右。</summary>
    private const string NumberFormat = "0.##########";

    public static string ReadText(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var workbook = new XLWorkbook(stream);

        var sheet = workbook.Worksheets.FirstOrDefault(w => w.Name == PreferredSheetName)
                    ?? workbook.Worksheets.FirstOrDefault()
                    ?? throw new InvalidDataException("工作簿里没有任何工作表。");

        var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;

        if (lastColumn == 0 || lastRow == 0)
        {
            throw new InvalidDataException($"工作表「{sheet.Name}」是空的。");
        }

        var builder = new StringBuilder();

        for (var rowNumber = 1; rowNumber <= lastRow; rowNumber++)
        {
            var row = sheet.Row(rowNumber);
            var cells = new List<string>(lastColumn);
            var hasContent = false;

            for (var column = 1; column <= lastColumn; column++)
            {
                var text = Format(row.Cell(column));
                cells.Add(text);

                if (text.Length > 0)
                {
                    hasContent = true;
                }
            }

            // 报表里常有整行空白做视觉分隔，拍平后不该变成空行噪音
            if (!hasContent)
            {
                continue;
            }

            builder.Append(string.Join('\t', cells));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    private static string Format(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

        return cell.DataType switch
        {
            XLDataType.DateTime => cell.GetDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            XLDataType.Number => cell.GetDouble().ToString(NumberFormat, CultureInfo.InvariantCulture),
            XLDataType.Boolean => cell.GetBoolean() ? "TRUE" : "FALSE",
            _ => cell.GetString().Trim(),
        };
    }
}
