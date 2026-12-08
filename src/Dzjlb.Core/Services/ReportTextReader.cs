namespace Dzjlb.Core.Services;

/// <summary>
/// 原始报告的统一读入口：按扩展名选解析器，统一产出「一行一条、按行可匹配」的文本。
///
/// 提取引擎只认文本（见 <see cref="ExtractionEngine"/>），所以"支持一种新仪器"
/// 从来不是两件事：读得出来 + 规则匹配得上。PDF 用 <see cref="PdfTextReader"/>，
/// Excel 报表用 <see cref="XlsxTextReader"/>；两者拍平后的行语义一致。
///
/// 不支持的扩展名必须给出可读原因，而不是静默返回空串 —— 空串在界面上会变成
/// "这份报告没有文本层"，把用户引向错误的排查方向。
/// </summary>
public static class ReportTextReader
{
    /// <summary>可提取的原始文件类型。</summary>
    public static readonly string[] SupportedExtensions = [".pdf", ".xlsx"];

    public static bool IsSupported(string fileName) =>
        SupportedExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    public static string ReadText(byte[] bytes, string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        return extension switch
        {
            ".pdf" => PdfTextReader.ReadText(bytes),
            ".xlsx" => XlsxTextReader.ReadText(bytes),
            _ => throw new InvalidDataException(
                $"暂不支持从 {extension} 中提取数据（当前支持 {string.Join(" / ", SupportedExtensions)}）。"),
        };
    }
}
