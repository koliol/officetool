using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dzjlb.Core.Services;

/// <summary>
/// 表单定义（模板 schema）的解析与校验。
///
/// 为什么校验放在 Core 而不是只在前端：模板结构决定了记录能不能被正确渲染与校验，
/// 而接口是公开的（脚本、将来的导入工具都会调）。前端校验只是"少一次往返"，
/// 真正的闸门必须在这一层 —— 一份结构非法但存进了库的模板，
/// 会在**所有**引用它的记录上同时爆掉。
/// </summary>
public static partial class FormSchema
{
    public const int MaxSections = 50;

    public const int MaxFieldsPerSection = 200;

    public const int MaxTableColumns = 40;

    /// <summary>固定行表格最多多少行（进针数 + 平均值/RSD 这类版式一般在 20 行以内）。</summary>
    public const int MaxFixedRows = 60;

    /// <summary>计算行支持的口径。前端渲染与打印也按这套实现。</summary>
    public static readonly string[] ComputedOperations = ["avg", "rsd", "sum", "min", "max", "sumrows"];

    /// <summary>公式列允许的字符：数字/字母/下划线/运算符/括号/空白（校验期拦截注入与函数调用）。</summary>
    private static readonly Regex FormulaChars = new(@"^[0-9A-Za-z_\.\s\+\-\*/\(\)]+$", RegexOptions.Compiled);

    /// <summary>
    /// 计算结果的修约口径。
    ///
    /// up / down 是「单向修约」：只往一个方向取，不四舍五入。
    /// 检验记录里常见的是 RSD 只进不舍 —— 宁可把波动报大一点，
    /// 也不能因为修约把超限的结果"抹"回限内。
    /// half-even 是中国药典的修约规则（四舍六入五成双），留作默认之外的严格口径。
    /// </summary>
    public static readonly string[] RoundingModes = ["none", "half-even", "up", "down"];

    /// <summary>字段类型白名单。前端渲染器与这里一一对应。</summary>
    /// <remarks>
    /// mixed = 「混合块」：一段文字 + 若干**内嵌控件**。作者在 content 里用
    /// <c>{{字段key}}</c> 占位，填写时占位处直接渲染成下拉/勾选/表格等控件，
    /// 文字与控件在同一个框里流动（对应"多行文本里嵌其他控件"的需求）。
    /// 内嵌控件的值写在记录数据的**顶层键**上（键全局唯一），
    /// 校验、提取、导出都不必为嵌套再走一套路径。
    /// </remarks>
    public static readonly string[] FieldTypes =
        ["text", "textarea", "number", "date", "datetime", "select", "checkbox", "table", "mixed"];

    /// <summary>表格列可用的类型：表格里不再允许嵌套表格。</summary>
    public static readonly string[] ColumnTypes = ["text", "textarea", "number", "date", "select", "checkbox"];

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex KeyPattern();

    /// <summary>解析并校验。返回错误列表（空表示通过）。</summary>
    public static FormSchemaValidation Validate(string? schemaJson)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            return new FormSchemaValidation(null, ["表单定义不能为空。"]);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(schemaJson);
        }
        catch (JsonException ex)
        {
            return new FormSchemaValidation(null, [$"表单定义不是合法 JSON：{ex.Message}"]);
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return new FormSchemaValidation(null, ["表单定义必须是 JSON 对象。"]);
            }

            if (!root.TryGetProperty("sections", out var sectionsElement) ||
                sectionsElement.ValueKind != JsonValueKind.Array)
            {
                return new FormSchemaValidation(null, ["表单定义缺少 sections 数组。"]);
            }

            var sections = new List<FormSection>();
            var sectionKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fieldKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var sectionIndex = 0;
            foreach (var sectionElement in sectionsElement.EnumerateArray())
            {
                var sectionPath = $"sections[{sectionIndex}]";
                sectionIndex++;

                if (sections.Count >= MaxSections)
                {
                    errors.Add($"分区数量超过上限 {MaxSections}。");
                    break;
                }

                var section = ReadSection(sectionElement, sectionPath, errors);
                if (section is null)
                {
                    continue;
                }

                if (!sectionKeys.Add(section.Key))
                {
                    errors.Add($"{sectionPath}.key 重复：{section.Key}");
                    continue;
                }

                foreach (var field in FormDefinition.Flatten(section.Fields))
                {
                    if (!fieldKeys.Add(field.Key))
                    {
                        errors.Add($"{sectionPath} 中字段 key 重复：{field.Key}（字段 key 必须在整份模板内唯一）");
                    }
                }

                sections.Add(section);
            }

            if (sections.Count == 0)
            {
                errors.Add("表单至少需要一个分区。");
            }

            if (sections.Sum(s => s.Fields.Count) == 0)
            {
                errors.Add("表单至少需要一个字段。");
            }

            var schema = errors.Count == 0 ? new FormDefinition(sections, ReadTitle(root)) : null;

            return new FormSchemaValidation(schema, errors);
        }
    }

    private static string ReadTitle(JsonElement root) =>
        root.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String
            ? title.GetString() ?? string.Empty
            : string.Empty;

    private static FormSection? ReadSection(JsonElement element, string path, List<string> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} 必须是对象。");
            return null;
        }

        var key = ReadString(element, "key");
        var title = ReadString(element, "title");

        if (string.IsNullOrWhiteSpace(key))
        {
            errors.Add($"{path}.key 不能为空。");
            return null;
        }

        if (!KeyPattern().IsMatch(key))
        {
            errors.Add($"{path}.key 不合法：{key}（只允许字母开头，字母/数字/下划线）");
            return null;
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            errors.Add($"{path}.title 不能为空。");
            return null;
        }

        var fields = new List<FormField>();

        if (element.TryGetProperty("fields", out var fieldsElement) && fieldsElement.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var fieldElement in fieldsElement.EnumerateArray())
            {
                var fieldPath = $"{path}.fields[{index}]";
                index++;

                if (fields.Count >= MaxFieldsPerSection)
                {
                    errors.Add($"{path} 字段数超过上限 {MaxFieldsPerSection}。");
                    break;
                }

                var field = ReadField(fieldElement, fieldPath, errors);
                if (field is not null)
                {
                    fields.Add(field);
                }
            }
        }
        else
        {
            errors.Add($"{path}.fields 必须是数组。");
        }

        return new FormSection(key, title, fields);
    }

    private static FormField? ReadField(JsonElement element, string path, List<string> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} 必须是对象。");
            return null;
        }

        var key = ReadString(element, "key");
        var label = ReadString(element, "label");
        var type = ReadString(element, "type").ToLowerInvariant();

        var failed = false;

        if (string.IsNullOrWhiteSpace(key) || !KeyPattern().IsMatch(key))
        {
            errors.Add($"{path}.key 不合法：{key}（只允许字母开头，字母/数字/下划线）");
            failed = true;
        }

        if (string.IsNullOrWhiteSpace(label))
        {
            errors.Add($"{path}.label 不能为空。");
            failed = true;
        }
        else if (label.Length > 100)
        {
            errors.Add($"{path}.label 超过 100 字。");
            failed = true;
        }

        if (!FieldTypes.Contains(type))
        {
            errors.Add($"{path}.type 不支持：{type}（可选 {string.Join(" / ", FieldTypes)}）");
            failed = true;
        }

        if (failed)
        {
            return null;
        }

        var options = ReadStringArray(element, "options");
        var columns = new List<FormColumn>();
        var children = new List<FormField>();
        var rowLabels = new List<string>();
        var computedRows = new List<TableComputedRow>();
        var parallelSize = 1;
        var mergeColumns = new List<string>();

        // 下拉字段的选项可以写死，也可以声明「来自台账」（如仪器型号 / 编号）。
        // 后者是必须的：写死的话每添一台仪器就要改一遍所有模板，改漏的会静默沿用旧清单。
        var optionsFrom = ReadString(element, "optionsFrom").Trim();

        if (optionsFrom.Length > 0 && optionsFrom is not ("instruments.model" or "instruments.no" or "instruments.detectors"))
        {
            errors.Add($"{path}.optionsFrom 不支持：{optionsFrom}（可选 instruments.model / instruments.no / instruments.detectors）");
            failed = true;
        }

        if (type == "select" && options.Count == 0 && optionsFrom.Length == 0)
        {
            errors.Add($"{path}（{label}）是下拉字段，必须提供 options 或 optionsFrom。");
            failed = true;
        }

        if (type == "mixed")
        {
            if (!element.TryGetProperty("fields", out var childElement) ||
                childElement.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"{path}（{label}）是混合块，必须提供 fields（内嵌控件）数组。");
                failed = true;
            }
            else
            {
                var childIndex = 0;
                foreach (var one in childElement.EnumerateArray())
                {
                    var childPath = $"{path}.fields[{childIndex}]";
                    childIndex++;

                    if (children.Count >= MaxFieldsPerSection)
                    {
                        errors.Add($"{childPath} 内嵌控件数超过上限 {MaxFieldsPerSection}。");
                        break;
                    }

                    var child = ReadField(one, childPath, errors);
                    if (child is null)
                    {
                        failed = true;
                        continue;
                    }

                    if (child.Type is "mixed" or "group")
                    {
                        errors.Add($"{childPath} 混合块不能再嵌套混合块。");
                        failed = true;
                        continue;
                    }

                    children.Add(child);
                }

                if (children.Count == 0)
                {
                    errors.Add($"{path}（{label}）至少需要一个内嵌控件。");
                    failed = true;
                }
            }
        }

        if (type == "table")
        {
            if (!element.TryGetProperty("columns", out var columnsElement) ||
                columnsElement.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"{path}（{label}）是表格字段，必须提供 columns 数组。");
                failed = true;
            }
            else
            {
                var columnKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var columnIndex = 0;

                foreach (var columnElement in columnsElement.EnumerateArray())
                {
                    var columnPath = $"{path}.columns[{columnIndex}]";
                    columnIndex++;

                    if (columns.Count >= MaxTableColumns)
                    {
                        errors.Add($"{path} 列数超过上限 {MaxTableColumns}。");
                        break;
                    }

                    var column = ReadColumn(columnElement, columnPath, errors);
                    if (column is null)
                    {
                        failed = true;
                        continue;
                    }

                    if (!columnKeys.Add(column.Key))
                    {
                        errors.Add($"{columnPath}.key 重复：{column.Key}");
                        failed = true;
                        continue;
                    }

                    columns.Add(column);
                }

                if (columns.Count == 0)
                {
                    errors.Add($"{path}（{label}）至少需要一列。");
                    failed = true;
                }

                rowLabels = ReadStringArray(element, "rowLabels");

                if (rowLabels.Count > MaxFixedRows)
                {
                    errors.Add($"{path} 固定行数超过上限 {MaxFixedRows}。");
                    failed = true;
                }

                if (rowLabels.Count > 0 && rowLabels.Any(string.IsNullOrWhiteSpace))
                {
                    errors.Add($"{path}.rowLabels 里有空行标签（每行都必须有名称）。");
                    failed = true;
                }

                // 两级表头：Group 相同的相邻列会被渲染成一个跨列父表头。
                // 允许分组不连续（中间插了无分组列），渲染时按连续段合并即可。
                computedRows = ReadComputedRows(element, path, columnKeys, rowLabels, errors, ref failed);

                // 平行样分组：每 parallelSize 行为一个样品组；mergeColumns 里的列在组内纵向合并
                parallelSize = ReadInt(element, "parallelSize", 1);

                if (parallelSize < 1 || parallelSize > 50)
                {
                    errors.Add($"{path}.parallelSize 必须是 1~50 的整数。");
                    failed = true;
                }

                mergeColumns = ReadStringArray(element, "mergeColumns");

                var badMergeColumns = mergeColumns.Where(k => !columnKeys.Contains(k)).ToList();

                if (badMergeColumns.Count > 0)
                {
                    errors.Add($"{path}.mergeColumns 引用了不存在的列：{string.Join(" / ", badMergeColumns)}");
                    failed = true;
                }

                // 计算列引用的列必须真实存在：引错列不会报错，只会在界面上显示一堆空白，
                // 而"算不出来"和"还没填"看起来是一样的。
                foreach (var column in columns.Where(c => c.Computation is not null))
                {
                    var computation = column.Computation!;
                    var referenced = new[] { computation.PeakArea, computation.Extinction, computation.Dilution, computation.RefColumn }
                        .Where(k => !string.IsNullOrWhiteSpace(k))
                        .Concat(computation.SumColumns ?? [])
                        .ToList();

                    var missing = referenced.Where(k => !columnKeys.Contains(k)).ToList();

                    if (missing.Count > 0)
                    {
                        errors.Add($"{path}.{column.Key}.computed 引用了不存在的列：{string.Join(" / ", missing)}");
                        failed = true;
                    }

                    if (computation.Op == "formula" && computation.Variables is not null)
                    {
                        var badCols = computation.Variables
                            .Where(kv => kv.Value.Kind == "column" && !columnKeys.Contains(kv.Value.Value))
                            .Select(kv => kv.Value.Value)
                            .ToList();

                        if (badCols.Count > 0)
                        {
                            errors.Add($"{path}.{column.Key}.computed 公式引用了不存在的列：{string.Join(" / ", badCols)}");
                            failed = true;
                        }
                    }

                    if (computation.Op is "groupavg" or "grouprsd")
                    {
                        if (!columnKeys.Contains(computation.TargetColumn))
                        {
                            errors.Add($"{path}.{column.Key}.computed 统计列不存在：{computation.TargetColumn}");
                            failed = true;
                        }

                        if (computation.GroupSize <= 0 && !columnKeys.Contains(computation.GroupBy))
                        {
                            errors.Add($"{path}.{column.Key}.computed 分组列不存在：{computation.GroupBy}");
                            failed = true;
                        }

                        if (string.Equals(computation.TargetColumn, column.Key, StringComparison.Ordinal))
                        {
                            errors.Add($"{path}.{column.Key}.computed 不能对自身做分组统计。");
                            failed = true;
                        }
                    }
                }
            }
        }

        if (failed)
        {
            return null;
        }

        return new FormField(
            key,
            label,
            type,
            ReadBool(element, "required"),
            ReadString(element, "placeholder"),
            ReadString(element, "help"),
            options,
            columns,
            ReadInt(element, "minRows"),
            ReadInt(element, "maxLength"),
            type == "select" && ReadBool(element, "multiple"),
            children,
            ReadString(element, "content"),
            rowLabels,
            computedRows,
            ReadVisibility(element, path, errors),
            optionsFrom,
            ReadBool(element, "printBlank"),
            parallelSize,
            mergeColumns);
    }

    /// <summary>解析显示条件（visibleWhen）。引用的字段是否存在，在表格之外不便校验，运行时按"取不到值=不显示"处理。</summary>
    private static FieldVisibility? ReadVisibility(JsonElement element, string path, List<string> errors)
    {
        if (!element.TryGetProperty("visibleWhen", out var visibility) ||
            visibility.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var field = ReadString(visibility, "field");
        var values = ReadStringArray(visibility, "in");

        if (string.IsNullOrWhiteSpace(field) || values.Count == 0)
        {
            errors.Add($"{path}.visibleWhen 必须提供 field 与 in（可取值列表）。");
            return null;
        }

        return new FieldVisibility(field, values);
    }

    /// <summary>
    /// 解析表格底部的自动计算行。列引用必须落在已声明的列上：
    /// 引用一个不存在的列，等于打印时少了半张表，却不会有任何提示。
    /// </summary>
    private static List<TableComputedRow> ReadComputedRows(
        JsonElement element,
        string path,
        HashSet<string> columnKeys,
        IReadOnlyList<string> rowLabels,
        List<string> errors,
        ref bool failed)
    {
        var result = new List<TableComputedRow>();

        if (!element.TryGetProperty("computedRows", out var rowsElement) ||
            rowsElement.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        var index = 0;

        foreach (var rowElement in rowsElement.EnumerateArray())
        {
            var rowPath = $"{path}.computedRows[{index}]";
            index++;

            if (rowElement.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{rowPath} 必须是对象。");
                failed = true;
                continue;
            }

            var label = ReadString(rowElement, "label");

            if (string.IsNullOrWhiteSpace(label))
            {
                errors.Add($"{rowPath}.label 不能为空。");
                failed = true;
                continue;
            }

            var op = ReadString(rowElement, "op").ToLowerInvariant();

            if (!ComputedOperations.Contains(op))
            {
                errors.Add($"{rowPath}.op 不支持：{op}（可选 {string.Join(" / ", ComputedOperations)}）");
                failed = true;
                continue;
            }

            var columns = ReadStringArray(rowElement, "columns");

            // columns 为空 = 对全部数值列计算（最常见用法）。强制作者逐列列出
            // 只会让模板更难维护，而"漏列一列"在打印时是看不出来的。
            var unknown = columns.Where(c => !columnKeys.Contains(c)).ToList();

            if (unknown.Count > 0)
            {
                errors.Add($"{rowPath}.columns 引用了不存在的列：{string.Join(" / ", unknown)}");
                failed = true;
                continue;
            }

            var rounding = ReadString(rowElement, "rounding").ToLowerInvariant();

            if (rounding.Length == 0)
            {
                rounding = "none";
            }

            if (!RoundingModes.Contains(rounding))
            {
                errors.Add(
                    $"{rowPath}.rounding 不支持：{rounding}（可选 {string.Join(" / ", RoundingModes)}）");
                failed = true;
                continue;
            }

            var decimals = ReadInt(rowElement, "decimals", -1);

            if (decimals < -1 || decimals > 6)
            {
                errors.Add($"{rowPath}.decimals 必须是 -1（自动）或 0~6。");
                failed = true;
                continue;
            }

            // 纵向求和（sumrows）：只对固定行表格有意义，行必须真实存在。
            // 为什么要显式列出参与求和的行，而不是让系统按命名猜：
            // 糖型的归组口径（如"含半乳糖但不含等数唾液酸"）是受监管的计算，
            // 写在模板里能被审核，藏在代码里不行。
            var rows = ReadStringArray(rowElement, "rows");

            if (op == "sumrows")
            {
                if (rowLabels.Count == 0)
                {
                    errors.Add($"{rowPath}（sumrows）只能用于带 rowLabels 的固定行表格。");
                    failed = true;
                    continue;
                }

                if (rows.Count == 0)
                {
                    errors.Add($"{rowPath}（sumrows）必须提供 rows（参与求和的行）。");
                    failed = true;
                    continue;
                }

                var unknownRows = rows
                    .Where(r => !rowLabels.Contains(r, StringComparer.Ordinal))
                    .ToList();

                if (unknownRows.Count > 0)
                {
                    errors.Add($"{rowPath}.rows 引用了不存在的行：{string.Join(" / ", unknownRows)}");
                    failed = true;
                    continue;
                }
            }

            result.Add(new TableComputedRow(label, op, columns, rounding, decimals, rows));
        }

        return result;
    }

    private static FormColumn? ReadColumn(JsonElement element, string path, List<string> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path} 必须是对象。");
            return null;
        }

        var key = ReadString(element, "key");
        var label = ReadString(element, "label");
        var type = ReadString(element, "type").ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(key) || !KeyPattern().IsMatch(key))
        {
            errors.Add($"{path}.key 不合法：{key}");
            return null;
        }

        if (string.IsNullOrWhiteSpace(label))
        {
            errors.Add($"{path}.label 不能为空。");
            return null;
        }

        if (!ColumnTypes.Contains(type))
        {
            errors.Add($"{path}.type 不支持：{type}（可选 {string.Join(" / ", ColumnTypes)}）");
            return null;
        }

        var options = ReadStringArray(element, "options");

        if (type == "select" && options.Count == 0)
        {
            errors.Add($"{path}（{label}）是下拉列，必须提供 options。");
            return null;
        }

        var computation = ReadComputation(element, path, type, errors);

        return new FormColumn(
            key,
            label,
            type,
            options,
            ReadString(element, "unit"),
            // -1 表示"未声明"：显示时按原样/自适应；声明了就严格按该小数位显示（SOP 要求）
            ReadInt(element, "precision", -1),
            ReadString(element, "group"),
            computation,
            // 列级打印留空：录入可填可存，打印时该列单元格不输出（如水质监测数值，纸面手写）
            ReadBool(element, "printBlank"));
    }

    /// <summary>解析计算列口径。引用的列是否存在，由表格层统一校验（那里才有完整列清单）。</summary>
    private static ColumnComputation? ReadComputation(
        JsonElement element,
        string path,
        string type,
        List<string> errors)
    {
        if (!element.TryGetProperty("computed", out var computed) ||
            computed.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var computedPath = $"{path}.computed";
        var op = ReadString(computed, "op").ToLowerInvariant();

        if (type != "number")
        {
            errors.Add($"{computedPath} 只能用于 number 列。");
            return null;
        }

        // 按行横向求和（sumcolumns）：一行一个样品时，合计 = 该行几个糖型列相加
        if (op == "sumcolumns")
        {
            var sumColumns = ReadStringArray(computed, "columns");

            if (sumColumns.Count == 0)
            {
                errors.Add($"{computedPath}.columns 不能为空（sumcolumns）。");
                return null;
            }

            var sumRounding = ReadString(computed, "rounding").ToLowerInvariant();

            if (sumRounding.Length == 0)
            {
                sumRounding = "none";
            }

            if (!RoundingModes.Contains(sumRounding))
            {
                errors.Add($"{computedPath}.rounding 不支持：{sumRounding}");
                return null;
            }

            return new ColumnComputation(
                op, "", "", "", "", "", "",
                sumColumns, sumRounding, ReadInt(computed, "decimals", -1));
        }

        // 受限四则运算：变量只能引用本行其他列 / 记录级字段 / 字面常量，不提供 eval/函数
        if (op == "formula")
        {
            var expr = ReadString(computed, "expr").Trim();

            if (expr.Length == 0 || expr.Length > 200 || !FormulaChars.IsMatch(expr))
            {
                errors.Add($"{computedPath}.expr 为空或含非法字符（只允许数字、字母、下划线、+ - * / ( ) 与空格）。");
                return null;
            }

            var vars = new Dictionary<string, FormulaRef>(StringComparer.Ordinal);

            if (!computed.TryGetProperty("vars", out var varsEl) || varsEl.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{computedPath}.vars 必须是对象（变量名 → 取值来源）。");
                return null;
            }

            foreach (var prop in varsEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"{computedPath}.vars.{prop.Name} 必须是对象（column / field / const 三选一）。");
                    return null;
                }

                var colRef = ReadString(prop.Value, "column");
                var fieldRef = ReadString(prop.Value, "field");
                var hasConst = prop.Value.TryGetProperty("const", out var constEl);
                var kinds = (colRef.Length > 0 ? 1 : 0) + (fieldRef.Length > 0 ? 1 : 0) + (hasConst ? 1 : 0);

                if (kinds != 1)
                {
                    errors.Add($"{computedPath}.vars.{prop.Name} 必须且只能指定 column / field / const 之一。");
                    return null;
                }

                if (hasConst)
                {
                    if (constEl.ValueKind != JsonValueKind.Number || !constEl.TryGetDouble(out _))
                    {
                        errors.Add($"{computedPath}.vars.{prop.Name}.const 必须是数字。");
                        return null;
                    }

                    vars[prop.Name] = new FormulaRef("const", constEl.GetRawText(), "");
                }
                else if (colRef.Length > 0)
                {
                    vars[prop.Name] = new FormulaRef("column", colRef, "");
                }
                else
                {
                    vars[prop.Name] = new FormulaRef("field", fieldRef, "");
                }
            }

            foreach (Match m in Regex.Matches(expr, @"[A-Za-z_][A-Za-z0-9_]*"))
            {
                if (!vars.ContainsKey(m.Value))
                {
                    errors.Add($"{computedPath}.expr 使用了未定义变量：{m.Value}");
                    return null;
                }
            }

            var fRounding = ReadString(computed, "rounding").ToLowerInvariant();

            if (fRounding.Length == 0)
            {
                fRounding = "none";
            }

            if (!RoundingModes.Contains(fRounding))
            {
                errors.Add($"{computedPath}.rounding 不支持：{fRounding}");
                return null;
            }

            var fDecimals = ReadInt(computed, "decimals", -1);

            if (fDecimals < -1 || fDecimals > 6)
            {
                errors.Add($"{computedPath}.decimals 必须是 -1（自动）或 0~6。");
                return null;
            }

            return new ColumnComputation(
                op, "", "", "", "", "", "", null, fRounding, fDecimals, vars, expr);
        }

        // 按样品分组统计：同一样品名的多行（复孔/平行）共享平均值与 RSD
        if (op is "groupavg" or "grouprsd")
        {
            var target = ReadString(computed, "column");
            var groupBy = ReadString(computed, "groupBy");
            var groupSize = ReadInt(computed, "groupSize", 0);

            if (string.IsNullOrWhiteSpace(target) ||
                (string.IsNullOrWhiteSpace(groupBy) && groupSize <= 0))
            {
                errors.Add($"{computedPath}（{op}）必须提供 column，并给出 groupBy 或 groupSize 之一。");
                return null;
            }

            if (groupSize < 0 || groupSize > 50)
            {
                errors.Add($"{computedPath}.groupSize 必须是 0（不用）或 1~50。");
                return null;
            }

            var gRounding = ReadString(computed, "rounding").ToLowerInvariant();

            if (gRounding.Length == 0)
            {
                gRounding = "none";
            }

            if (!RoundingModes.Contains(gRounding))
            {
                errors.Add($"{computedPath}.rounding 不支持：{gRounding}");
                return null;
            }

            var gDecimals = ReadInt(computed, "decimals", -1);

            if (gDecimals < -1 || gDecimals > 6)
            {
                errors.Add($"{computedPath}.decimals 必须是 -1（自动）或 0~6。");
                return null;
            }

            return new ColumnComputation(
                op, "", "", "", "", "", "", null, gRounding, gDecimals, null, "", target, groupBy, groupSize);
        }

        if (op != "externalstandard")
        {
            errors.Add($"{computedPath}.op 不支持：{op}（可选 externalstandard / sumcolumns / formula / groupavg / grouprsd）");
            return null;
        }

        var peakArea = ReadString(computed, "peakArea");
        var refColumn = ReadString(computed, "refColumn");
        var refMatch = ReadString(computed, "refMatch");
        var refConcentration = ReadString(computed, "refConcentration");

        if (string.IsNullOrWhiteSpace(peakArea) ||
            string.IsNullOrWhiteSpace(refColumn) ||
            string.IsNullOrWhiteSpace(refMatch) ||
            string.IsNullOrWhiteSpace(refConcentration))
        {
            errors.Add($"{computedPath} 必须提供 peakArea / refColumn / refMatch / refConcentration。");
            return null;
        }

        return new ColumnComputation(
            op,
            peakArea,
            ReadString(computed, "extinction"),
            ReadString(computed, "dilution"),
            refColumn,
            refMatch,
            refConcentration);
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False &&
        value.GetBoolean();

    private static int ReadInt(JsonElement element, string name, int fallback = 0)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
            _ => fallback,
        };
    }

    private static List<string> ReadStringArray(JsonElement element, string name)
    {
        var result = new List<string>();

        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                result.Add(item.GetString()!.Trim());
            }
        }

        return result;
    }
}

/// <summary>校验结果。<see cref="Schema"/> 仅在无错误时非空。</summary>
public sealed record FormSchemaValidation(FormDefinition? Schema, IReadOnlyList<string> Errors)
{
    public bool IsValid => Schema is not null && Errors.Count == 0;
}

/// <summary>
/// 解析后的表单结构。命名上与静态校验器 <see cref="FormSchema"/> 区分开：
/// 一个是"规则"，一个是"数据"，混用同一个名字会让调用处读不出意图。
/// </summary>
public sealed record FormDefinition(IReadOnlyList<FormSection> Sections, string Title)
{
    /// <summary>字段 key → 字段定义。渲染与提取映射都靠它做交叉校验。</summary>
    /// <remarks>包含分组容器的子字段（子字段的值也存在记录数据的顶层）。</remarks>
    public Dictionary<string, FormField> FieldIndex() =>
        Flatten(Sections.SelectMany(s => s.Fields)).ToDictionary(f => f.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>把混合块摊平：内嵌控件才是真正的数据字段，块本身不存值。</summary>
    public static IEnumerable<FormField> Flatten(IEnumerable<FormField> fields)
    {
        foreach (var field in fields)
        {
            if (field.IsMixed)
            {
                foreach (var child in field.Fields)
                {
                    yield return child;
                }

                continue;
            }

            yield return field;
        }
    }
}

public sealed record FormSection(string Key, string Title, IReadOnlyList<FormField> Fields);

public sealed record FormField(
    string Key,
    string Label,
    string Type,
    bool Required,
    string Placeholder,
    string Help,
    IReadOnlyList<string> Options,
    IReadOnlyList<FormColumn> Columns,
    int MinRows,
    int MaxLength,
    bool Multiple = false,
    IReadOnlyList<FormField>? Children = null,
    string Content = "",
    IReadOnlyList<string>? RowLabels = null,
    IReadOnlyList<TableComputedRow>? ComputedRows = null,
    FieldVisibility? VisibleWhen = null,
    string OptionsFrom = "",
    bool PrintBlank = false,
    int ParallelSize = 1,
    IReadOnlyList<string>? MergeColumns = null)
{
    public bool IsTable => Type == "table";

    /// <summary>混合块：一段文字 + 内嵌控件（content 里用 {{key}} 占位）</summary>
    public bool IsMixed => Type == "mixed";

    /// <summary>
    /// 打印留白：即使填了值也不打印，留出横线手写。
    /// 用于仪器编号、色谱柱编号这类"必须现场手写"的内容——
    /// 系统里选一次是为了省事，纸上仍以手写为准。
    /// </summary>
    public bool IsPrintBlank => PrintBlank;

    public IReadOnlyList<FormField> Fields => Children ?? [];

    /// <summary>
    /// 固定行表格（如「质控样品进针数 1/2/3、平均值、RSD」）。
    /// 有值时不再让用户增删行，行数由模板决定 —— 检验记录的行标签本身就是标准格式，
    /// 允许随手加行会让不同人填出的表格对不上。
    /// </summary>
    public bool HasFixedRows => RowLabels is { Count: > 0 };

    /// <summary>行标签（空表示自由行表格）。</summary>
    public IReadOnlyList<string> Rows => RowLabels ?? [];

    /// <summary>自动计算行（平均值 / RSD），只用于展示与打印，不落库。</summary>
    public IReadOnlyList<TableComputedRow> Computed => ComputedRows ?? [];
}

public sealed record FormColumn(
    string Key,
    string Label,
    string Type,
    IReadOnlyList<string> Options,
    string Unit,
    int Precision,
    string Group = "",
    ColumnComputation? Computation = null,
    // 打印时该列留空（录入照常保存，仅纸面不出数）——用于水检测等过程数值
    bool PrintBlank = false)
{
    /// <summary>由其他单元格算出来的列（如「表达量」），界面上只读。</summary>
    public bool IsComputed => Computation is not null;
}

/// <summary>
/// 计算列的外标法口径：<c>表达量 = 供试品峰面积 ÷ 参比品峰面积 × 参比浓度 × 稀释倍数 × (参比消光系数 ÷ 供试品消光系数)</c>。
///
/// 之所以只做这一个具名口径、而不是搞一个通用表达式引擎：
/// 公式是 SOP 定的、形状固定，具名口径可以被审核、可以在测试里钉死；
/// 通用表达式会把它变成"可配置的逻辑"，一旦配错，错在哪儿没人看得懂。
/// 消光系数缺省时按两者相同处理（比值 1）——多数项目确实相同。
/// </summary>
public sealed record ColumnComputation(
    string Op,
    string PeakArea,
    string Extinction,
    string Dilution,
    string RefColumn,
    string RefMatch,
    string RefConcentrationField,
    IReadOnlyList<string>? SumColumns = null,
    string Rounding = "none",
    int Decimals = -1,
    IReadOnlyDictionary<string, FormulaRef>? Variables = null,
    string Expression = "",
    string TargetColumn = "",
    string GroupBy = "",
    int GroupSize = 0);

/// <summary>公式变量取值来源：Kind = column（本行某列）/ field（记录级字段）/ const（字面数字）。</summary>
public sealed record FormulaRef(string Kind, string Value, string Extra = "");

/// <summary>
/// 字段的显示条件：当 <paramref name="Field"/> 的取值属于 <paramref name="Values"/> 时才显示。
/// 用于"一个模板承载多个平台变体"（如表达量的平台 1/2 × 参比品已有/需制备）。
/// 隐藏的字段不参与必填校验 —— 否则用户会被看不见的必填项卡住。
/// </summary>
public sealed record FieldVisibility(string Field, IReadOnlyList<string> Values);

/// <summary>
/// 表格底部的自动计算行（如「平均值」「RSD(%)」「RSD 单向修约(%)」）。
/// 只对列出的数值列计算，不写进记录数据 —— 它是数据的派生物，
/// 存下来会与明细不一致（改了明细忘了重算），打印时现算即可。
/// </summary>
/// <param name="Rounding">
/// 修约口径：none（不修约）/ half-even（四舍六入五成双）/ up（只进不舍）/ down（只舍不进）。
/// 单向修约的意义：宁可把波动报大一点，也不能因修约把超限结果抹回限内。
/// </param>
/// <param name="Decimals">保留小数位；-1 表示按列精度或原值输出。</param>
/// <param name="Rows">
/// sumrows 口径下参与求和的固定行标签（横向求和：把几行的值加起来放进本行）。
/// 其他口径忽略此项。
/// </param>
public sealed record TableComputedRow(
    string Label,
    string Op,
    IReadOnlyList<string> Columns,
    string Rounding = "none",
    int Decimals = -1,
    IReadOnlyList<string>? Rows = null);
