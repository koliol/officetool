namespace Dzjlb.Core.Services;

/// <summary>
/// 随产品发布的内置内容（表单模板 + 提取规则）。
///
/// 放在 Core 常量里而不是数据库初始化脚本里，图的是两件事：
/// 1. 升级时能按版本号判断"内置内容该更新了"，而用户自建的模板不受影响；
/// 2. 单元测试可以直接拿这份 JSON 跑规则引擎，测的就是线上那一份，不另写夹具。
/// </summary>
public static class BuiltInContent
{
    /// <summary>一条内置内容：模板 + 配套规则，二者必须同版本发布。</summary>
    public sealed record BuiltInDefinition(
        string TemplateCode,
        string TemplateName,
        string TemplateDescription,
        string TemplateSchema,
        string RuleCode,
        string RuleName,
        string RuleDescription,
        string RuleJson,
        int Version,
        string Category = "理化检验");

    /// <summary>
    /// 全部内置内容。加一类新仪器只需要在这里加一条，
    /// 播种逻辑（BuiltInContentSeeder）不再逐项写死。
    /// </summary>
    public static IReadOnlyList<BuiltInDefinition> Definitions { get; } =
    [
        new(
            InsolubleParticlesTemplateCode,
            InsolubleParticlesTemplateName,
            "按中国药典 0903 不溶性微粒检查法设计的记录表，支持从仪器导出的 PDF 自动带入数据。",
            InsolubleParticlesTemplateSchema,
            InsolubleParticlesRuleCode,
            InsolubleParticlesRuleName,
            "从仪器导出的不溶性微粒报告 PDF 中抽取样品信息、逐样品计数与结论。",
            InsolubleParticlesRule,
            InsolubleParticlesVersion),
        new(
            ApssTemplateCode,
            ApssTemplateName,
            "LiQuilaz 颗粒计数器 Series Average Data Report 的记录表：一个系列一行，计数取系列累积平均值。",
            ApssTemplateSchema,
            ApssRuleCode,
            ApssRuleName,
            "从 APSS（LiQuilaz）系列平均报告中逐系列抽取项目号、样品名、检测时间与 ≥2/10/25μm 累积计数平均值。",
            ApssRule,
            ApssVersion),
    ];

    /// <summary>不溶性微粒检查记录模板编码。</summary>
    public const string InsolubleParticlesTemplateCode = "INSOLUBLE_PARTICLES";

    /// <summary>不溶性微粒提取规则编码。</summary>
    public const string InsolubleParticlesRuleCode = "insoluble_particles";

    /// <summary>内置模板/规则的版本。内容变化时 +1，升级时据此覆盖内置副本。</summary>
    public const int InsolubleParticlesVersion = 1;

    public const string InsolubleParticlesTemplateName = "不溶性微粒检查记录";

    public const string InsolubleParticlesRuleName = "不溶性微粒（仪器报告）";

    /// <summary>
    /// 不溶性微粒记录的表单定义。
    ///
    /// 字段划分对应中国药典 0903 的常见记录结构：基本信息 / 测定结果 / 结论。
    /// 表格列固定为「样品编号 / ≥10μm / ≥25μm / 结论」，
    /// 与规则里 tableRows 的命名组一一对应 —— 两边改一处就必须改另一处，
    /// 所以测试里有一条专门断言"规则的目标字段都能在模板里找到"。
    /// </summary>
    public const string InsolubleParticlesTemplateSchema = """
    {
      "title": "不溶性微粒检查记录",
      "sections": [
        {
          "key": "basic",
          "title": "基本信息",
          "fields": [
            { "key": "productName", "label": "样品名称", "type": "text", "required": true, "placeholder": "如 注射用头孢曲松钠" },
            { "key": "batchNo", "label": "批号", "type": "text", "required": true, "placeholder": "如 20260901" },
            { "key": "specification", "label": "规格", "type": "text", "placeholder": "如 1.0g" },
            { "key": "testDate", "label": "检验日期", "type": "date", "required": true },
            { "key": "instrumentNo", "label": "仪器编号", "type": "text" },
            {
              "key": "method",
              "label": "检验方法",
              "type": "select",
              "required": true,
              "options": [ "显微计数法", "光阻法" ]
            }
          ]
        },
        {
          "key": "results",
          "title": "测定结果",
          "fields": [
            {
              "key": "items",
              "label": "逐样品测定结果",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "每个容器（或每个样品）一行；单位：粒/容器",
              "columns": [
                { "key": "sampleNo", "label": "样品编号", "type": "text" },
                { "key": "ge10", "label": "≥10μm", "type": "number", "unit": "粒/容器" },
                { "key": "ge25", "label": "≥25μm", "type": "number", "unit": "粒/容器" },
                { "key": "conclusion", "label": "单项结论", "type": "select", "options": [ "符合", "不符合" ] }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "结论与签署",
          "fields": [
            {
              "key": "result",
              "label": "总体结论",
              "type": "select",
              "required": true,
              "options": [ "符合规定", "不符合规定" ]
            },
            { "key": "analyst", "label": "检验人", "type": "text" },
            { "key": "reviewer", "label": "复核人", "type": "text" },
            { "key": "remark", "label": "备注", "type": "textarea", "maxLength": 1000 }
          ]
        }
      ]
    }
    """;

    /// <summary>
    /// 不溶性微粒的提取规则。
    ///
    /// 面向的输入是仪器/系统导出的**文本型 PDF**，典型版面：
    /// <code>
    /// 样品名称：注射用头孢曲松钠
    /// 批号：20260901
    /// 检验日期：2026-10-12
    /// 1      12      3      符合
    /// 2       9      1      符合
    /// 结论：符合规定
    /// </code>
    /// 表格行给了两条模式：带结论列的、不带结论列的（不同仪器导出不一样）。
    /// </summary>
    public const string InsolubleParticlesRule = """
    {
      "templateCode": "INSOLUBLE_PARTICLES",
      "version": 1,
      "targets": [
        {
          "field": "productName",
          "label": "样品名称",
          "extractors": [
            { "type": "labelValue", "labels": [ "样品名称", "品名", "检品名称", "Sample Name" ] }
          ]
        },
        {
          "field": "batchNo",
          "label": "批号",
          "extractors": [
            { "type": "labelValue", "labels": [ "批号", "生产批号", "Lot No", "Batch No" ] }
          ]
        },
        {
          "field": "specification",
          "label": "规格",
          "extractors": [
            { "type": "labelValue", "labels": [ "规格", "Specification" ] }
          ]
        },
        {
          "field": "testDate",
          "label": "检验日期",
          "extractors": [
            { "type": "labelValue", "labels": [ "检验日期", "检测日期", "报告日期" ] },
            { "type": "regex", "patterns": [ "检验日期[:\\s]*(?<v>\\d{4}[-/年]\\d{1,2}[-/月]\\d{1,2})" ] }
          ]
        },
        {
          "field": "instrumentNo",
          "label": "仪器编号",
          "extractors": [
            { "type": "labelValue", "labels": [ "仪器编号", "仪器型号", "设备编号" ] }
          ]
        },
        {
          "field": "method",
          "label": "检验方法",
          "extractors": [
            { "type": "regex", "patterns": [ "(?<v>显微计数法|光阻法)" ] },
            { "type": "labelValue", "labels": [ "检验方法", "检测方法" ] }
          ]
        },
        {
          "field": "items",
          "label": "逐样品测定结果",
          "kind": "table",
          "extractors": [
            {
              "type": "tableRows",
              "minRows": 1,
              "rowPattern": "^(?<sampleNo>[A-Za-z\\u4e00-\\u9fa5]{0,6}[-_]?\\d{1,4}[A-Za-z]?)\\s{1,}(?<ge10>\\d{1,7})\\s{1,}(?<ge25>\\d{1,7})(?:\\s{1,}(?<conclusion>符合|不符合|合格|不合格))?$",
              "columns": { "sampleNo": "sampleNo", "ge10": "ge10", "ge25": "ge25", "conclusion": "conclusion" },
              "stopPatterns": [ "^备注", "^检验人", "^复核人", "^结论", "^审核" ]
            },
            {
              "type": "tableRows",
              "minRows": 1,
              "rowPattern": "^(?<sampleNo>\\d{1,3})\\s{1,}(?<ge10>\\d{1,7})\\s{1,}(?<ge25>\\d{1,7})$",
              "columns": { "sampleNo": "sampleNo", "ge10": "ge10", "ge25": "ge25" }
            }
          ]
        },
        {
          "field": "result",
          "label": "总体结论",
          "extractors": [
            {
              "type": "regex",
              "patterns": [ "(?:结论|判定)[:：\\s]*(?<v>符合规定|不符合规定|符合|不合格|合格)" ],
              "map": { "符合": "符合规定", "合格": "符合规定", "不合格": "不符合规定" }
            },
            { "type": "regex", "patterns": [ "(?<v>符合规定|不符合规定)" ] }
          ]
        }
      ]
    }
    """;

    // ── APSS / LiQuilaz 系列平均 ────────────────────────────────────

    /// <summary>APSS 颗粒计数记录模板编码。</summary>
    public const string ApssTemplateCode = "APSS_SERIES_AVERAGES";

    /// <summary>APSS 提取规则编码。</summary>
    public const string ApssRuleCode = "apss_series_averages";

    public const int ApssVersion = 1;

    public const string ApssTemplateName = "颗粒计数记录（APSS 系列平均）";

    public const string ApssRuleName = "APSS 颗粒计数（系列平均报告）";

    /// <summary>
    /// APSS 记录的表单定义。
    ///
    /// 与不溶性微粒模板的关键差别：**一个系列一行**。一份 PDF 里可能有多个系列
    /// （不同项目号/样品），它们在同一张表里逐行排列，而不是拆成多条记录 ——
    /// 这是业务确认过的落库口径（一份文件 = 一条记录 = 一条原始数据凭证）。
    /// 表格列 key 必须与规则里 seriesAverages 的 columns 映射一致。
    /// </summary>
    public const string ApssTemplateSchema = """
    {
      "title": "颗粒计数记录（APSS 系列平均）",
      "sections": [
        {
          "key": "basic",
          "title": "报告信息",
          "fields": [
            { "key": "instrumentId", "label": "仪器编号", "type": "text", "placeholder": "如 E20" },
            { "key": "sampler", "label": "采样器", "type": "text", "placeholder": "如 Syringe" },
            { "key": "calibratedAt", "label": "校准时间", "type": "text", "placeholder": "如 6/27/2019 3:24:40PM" },
            { "key": "method", "label": "检验方法", "type": "select", "required": true, "options": [ "光阻法" ] }
          ]
        },
        {
          "key": "results",
          "title": "系列平均结果",
          "fields": [
            {
              "key": "items",
              "label": "逐系列结果",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "每个 Series 一行；计数为 Series Averages 的累积计数平均值，单位：粒/容器",
              "columns": [
                { "key": "projectNo", "label": "项目号", "type": "text" },
                { "key": "sampleName", "label": "样品名称", "type": "text" },
                { "key": "seriesDate", "label": "检测时间", "type": "text" },
                { "key": "containers", "label": "容器数", "type": "number" },
                { "key": "volume", "label": "容器体积(mL)", "type": "number" },
                { "key": "dilution", "label": "稀释倍数", "type": "number" },
                { "key": "ge2", "label": "≥2μm", "type": "number", "unit": "粒/容器" },
                { "key": "ge10", "label": "≥10μm", "type": "number", "unit": "粒/容器" },
                { "key": "ge25", "label": "≥25μm", "type": "number", "unit": "粒/容器" },
                { "key": "samples", "label": "处理样本数", "type": "number" }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "结论与签署",
          "fields": [
            {
              "key": "result",
              "label": "总体结论",
              "type": "select",
              "options": [ "符合规定", "不符合规定" ]
            },
            { "key": "analyst", "label": "检验人", "type": "text" },
            { "key": "reviewer", "label": "复核人", "type": "text" },
            { "key": "remark", "label": "备注", "type": "textarea", "maxLength": 1000 }
          ]
        }
      ]
    }
    """;

    /// <summary>
    /// APSS 提取规则。
    ///
    /// 只抽两类东西：
    /// 1. 逐系列的结果表（seriesAverages，见 ExtractionRule.cs 的说明）；
    /// 2. 仪器编号与校准时间（报告头部 Sampler 行）。
    ///
    /// 刻意不抽"检验日期"：报告每页页眉都有打印时间、每个系列又有各自的
    /// Series Date &amp; Time，单靠行式正则无法判断该取哪一个 —— 与其给一个
    /// 看起来合理、实际可能取错页眉的值，不如留空让人填。
    /// </summary>
    public const string ApssRule = """
    {
      "templateCode": "APSS_SERIES_AVERAGES",
      "version": 1,
      "targets": [
        {
          "field": "items",
          "label": "逐系列结果",
          "kind": "table",
          "extractors": [
            {
              "type": "seriesAverages",
              "channels": { "2": "ge2", "10": "ge10", "25": "ge25" },
              "columns": {
                "projectNo": "projectNo",
                "sampleName": "sampleName",
                "seriesDate": "seriesDate",
                "containers": "containers",
                "volume": "volume",
                "dilution": "dilution",
                "samples": "samples"
              }
            }
          ]
        },
        {
          "field": "instrumentId",
          "label": "仪器编号",
          "extractors": [
            { "type": "regex", "patterns": [ "LiQuilaz[- ](?<v>[A-Za-z0-9]{1,8})" ] }
          ]
        },
        {
          "field": "calibratedAt",
          "label": "校准时间",
          "extractors": [
            { "type": "regex", "patterns": [ "Calibrated\\s+(?<v>\\d{1,2}/\\d{1,2}/\\d{2,4}\\s+\\d{1,2}:\\d{2}:\\d{2}\\s*[AP]M)" ] }
          ]
        }
      ]
    }
    """;
}
