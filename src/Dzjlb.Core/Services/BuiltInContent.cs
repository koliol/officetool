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
        new(
            ProteinTemplateCode,
            ProteinTemplateName,
            "Lunatic 蛋白浓度报告（37℃ 等温法）的记录表：逐孔浓度明细 + 每样品组平均值与 RSD。",
            ProteinTemplateSchema,
            ProteinRuleCode,
            ProteinRuleName,
            "从 Lunatic 导出的 xlsx 报告中抽取实验信息与逐孔浓度明细（280nm / 浓度 / 平均值 / RSD）。",
            ProteinRule,
            ProteinVersion),
        new(
            GlycanTemplateCode,
            GlycanTemplateName,
            "N 糖谱（UPLC-FLR）记录表：命名糖型逐个列出，未命名峰合并为一行合计占比。",
            GlycanTemplateSchema,
            GlycanRuleCode,
            GlycanRuleName,
            "从 Empower 的 Multi Sample Summary 中抽取每个样品的命名糖型（保留时间/峰面积/占比）与未命名峰合计。",
            GlycanRule,
            GlycanVersion),
        new(
            GlycanTypeTemplateCode,
            GlycanTypeTemplateName,
            "HILIC-FLR-UPLC 糖型分析记录：按糖型竖排录入占比，派生合计与修约由模板自动计算。",
            GlycanTypeTemplateSchema,
            string.Empty,
            string.Empty,
            "（暂未配置提取规则：Empower 峰表到糖型行映射待真实报告确认后补充）",
            string.Empty,
            GlycanTypeVersion),
        new(
            ExpressionTemplateCode,
            ExpressionTemplateName,
            "ProA-HPLC 表达量记录：一个模板承载平台 1/2 × 参比品已有/需制备四种变体，表达量按外标法自动计算。",
            ExpressionTemplateSchema,
            string.Empty,
            string.Empty,
            "（暂未配置提取规则：Empower ProA-HPLC 报告样本尚未提供）",
            string.Empty,
            ExpressionVersion),
    ];

    /// <summary>不溶性微粒检查记录模板编码。</summary>
    public const string InsolubleParticlesTemplateCode = "INSOLUBLE_PARTICLES";

    /// <summary>不溶性微粒提取规则编码。</summary>
    public const string InsolubleParticlesRuleCode = "insoluble_particles";

    /// <summary>内置模板/规则的版本。内容变化时 +1，升级时据此覆盖内置副本。</summary>
    /// <remarks>
    /// v2（2026-12-08）：按正式记录模板重做——水检测与供试品分两张表（粒/25ml 与 粒/容器），
    /// 补过程参数（进样器规格、吹风、静置、取样体积、预冲量），并加「其他粒径水平」可选表。
    /// v3（2026-12-08）：**规程文字回到记录里**。参数从独立字段改回混排块内嵌控件——
    /// 检验记录的文字是标准操作程序的一部分，只留空字段会让人看不出这一步在做什么。
    /// 已部署实例的旧记录保留自身 schema 快照，不受影响。
    /// </remarks>
    public const int InsolubleParticlesVersion = 3;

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
          "key": "procedure",
          "title": "方法与过程",
          "fields": [
            {
              "key": "methodBlock",
              "label": "方法与仪器",
              "type": "mixed",
              "content": "方法：{{method}}\n仪器：不溶性微粒仪 APSS-2000（编号：{{instrumentNo}}）",
              "fields": [
                { "key": "method", "label": "方法", "type": "select", "required": true, "options": [ "光阻法" ] },
                { "key": "instrumentNo", "label": "仪器编号", "type": "text", "placeholder": "编号" }
              ]
            },
            {
              "key": "step1",
              "label": "过程 1",
              "type": "mixed",
              "content": "1. 以下各项操作均在超净工作台中进行。将不溶性微粒检测仪置于超净工作台中，选择 {{syringeVolumeMl}} ml 规格进样器，吹风 {{purgeMinutes}} min 后开启不溶性微粒检测仪，关闭超净台吹风进行后续各项操作。",
              "fields": [
                { "key": "syringeVolumeMl", "label": "进样器规格", "type": "number", "unit": "ml" },
                { "key": "purgeMinutes", "label": "吹风时间", "type": "number", "unit": "min" }
              ]
            },
            {
              "key": "step2",
              "label": "过程 2",
              "type": "mixed",
              "content": "2. 供试品处理：取 {{vialCount}} 支供试品，小心缓慢转动 20 次，于超净台内小心开启瓶盖，并用酒精棉小心擦拭胶塞表面，用移液器小心合并供试品溶液置于预先洗净的西林瓶中，合并后小心缓慢转动 20 次使溶液混匀，静置 {{standMinutes}} min 脱气泡。",
              "fields": [
                { "key": "vialCount", "label": "供试品支数", "type": "number", "unit": "支" },
                { "key": "standMinutes", "label": "静置时间", "type": "number", "unit": "min" }
              ]
            },
            {
              "key": "step3",
              "label": "过程 3（水检测）",
              "type": "mixed",
              "content": "3. 水检测：取超纯水于合适的容器内直接置于取样器上，连续进样 6 次，每次吸取 {{waterDrawMl}} ml 超纯水，弃第一次测定数据，取后续 5 次测定数据平均值作为测定结果。要求每 25ml 水中，≥10μm 的不溶性微粒应 ≤25 粒，≥25μm 的不溶性微粒数应 ≤5 粒。",
              "fields": [
                { "key": "waterDrawMl", "label": "每次吸取超纯水", "type": "number", "unit": "ml" }
              ]
            },
            {
              "key": "waterItems",
              "label": "超纯水结果",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "水与供试品可能在同一份 PDF，也可能分属两个文件；单位 粒/25ml（仪器容器体积即 25mL）",
              "columns": [
                { "key": "sampleNo", "label": "样品", "type": "text" },
                { "key": "ge2", "label": "≥2μm", "type": "number", "unit": "粒/25ml" },
                { "key": "ge10", "label": "≥10μm", "type": "number", "unit": "粒/25ml" },
                { "key": "ge25", "label": "≥25μm", "type": "number", "unit": "粒/25ml" },
                { "key": "conform", "label": "是否符合规定", "type": "select", "options": [ "是", "否" ] }
              ]
            },
            {
              "key": "step4",
              "label": "过程 4（供试品检测）",
              "type": "mixed",
              "content": "4. 供试品检测：取装有供试品溶液的西林瓶置于取样器上，进样时以手缓慢转动，使溶液均匀取样（避免取样针触底、避免产生气泡），由仪器抽取 {{sampleDrawMl}} ml 溶液，预冲量设置为 {{preflushMl}} ml，依法测定 4 次，弃第一次测定数据，取后续 3 次测定数据的平均值作为测定结果，根据取样体积与每个容器的标示装量体积，计算每个容器所含的微粒数。统计并记录每个容器中 ≥10μm、≥25μm、≥2μm 的微粒数。",
              "fields": [
                { "key": "sampleDrawMl", "label": "供试品取样体积", "type": "number", "unit": "ml" },
                { "key": "preflushMl", "label": "预冲量", "type": "number", "unit": "ml" }
              ]
            },
            {
              "key": "items",
              "label": "逐容器结果",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "测定 4 次、弃首次、取后 3 次平均值；单位 粒/容器",
              "columns": [
                { "key": "sampleNo", "label": "样品/容器", "type": "text" },
                { "key": "ge2", "label": "≥2μm", "type": "number", "unit": "粒/容器" },
                { "key": "ge10", "label": "≥10μm", "type": "number", "unit": "粒/容器" },
                { "key": "ge25", "label": "≥25μm", "type": "number", "unit": "粒/容器" },
                { "key": "conform", "label": "是否符合规定", "type": "select", "options": [ "是", "否" ] }
              ]
            }
          ]
        },
        {
          "key": "extra",
          "title": "其他粒径水平（可选）",
          "fields": [
            {
              "key": "extraItems",
              "label": "附加粒径结果",
              "type": "table",
              "help": "仅部分项目需要；粒径与数值由检验人填写，提取不会带入",
              "columns": [
                { "key": "scope", "label": "适用对象", "type": "select", "options": [ "超纯水", "供试品" ] },
                { "key": "size", "label": "粒径", "type": "number", "unit": "μm" },
                { "key": "count", "label": "微粒数", "type": "number" }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "结论与签署",
          "fields": [
            { "key": "result", "label": "总体结论", "type": "select", "options": [ "符合规定", "不符合规定" ] },
            { "key": "analyst", "label": "检验人", "type": "text" },
            { "key": "reviewer", "label": "复核人", "type": "text" },
            { "key": "remark", "label": "备注", "type": "textarea", "maxLength": 1000 }
          ]
        }
      ]
    }
    """;

    /// <summary>
    /// 不溶性微粒的提取规则（v3：对应正式记录模板）。
    ///
    /// 面向 APSS（LiQuilaz）的 Series Average Data Report。三条关键口径：
    ///
    /// 1. **水与供试品可能在同一个 PDF，也可能各是一个 PDF**。同在一个文件时按样品名分流：
    ///    样品名命中「超纯水／纯化水／water」的进「水检测」表，其余进「供试品」表；
    ///    分成两个文件时分别解析两次即可 —— 每次只会填到自己那张表。
    /// 2. **水表单位是 粒/25ml，仪器报的是 粒/容器**。实测水系列的容器体积恒为 25.00mL，
    ///    两者数值相同，因此直接取原值。这里**不做隐式折算**：一旦体积不是 25mL，
    ///    宁可让数值对不上被发现，也不能把折算过的数字当原始数据存档。
    /// 3. **计数向上取整**（<c>"rounding": "ceil"</c>）：仪器给的是平均值（如 738.33），
    ///    记录上按"不足一粒也算一粒"记整数 —— 取整方式显式写在规则里，
    ///    不做隐式处理，否则别的报告类型会莫名其妙丢精度。
    /// </summary>
    public const string InsolubleParticlesRule = """
    {
      "templateCode": "INSOLUBLE_PARTICLES",
      "version": 3,
      "targets": [
        {
          "field": "waterItems",
          "label": "超纯水结果",
          "kind": "table",
          "extractors": [
            {
              "type": "seriesAverages",
              "includeSamplePattern": "超纯水|纯化水|\\bwater\\b",
              "rounding": "ceil",
              "channels": { "2": "ge2", "10": "ge10", "25": "ge25" },
              "columns": {
                "projectNo": "",
                "sampleName": "sampleNo",
                "seriesDate": "",
                "containers": "",
                "volume": "",
                "dilution": "",
                "samples": ""
              }
            }
          ]
        },
        {
          "field": "items",
          "label": "逐容器结果",
          "kind": "table",
          "extractors": [
            {
              "type": "seriesAverages",
              "excludeSamplePattern": "超纯水|纯化水|\\bwater\\b",
              "rounding": "ceil",
              "channels": { "2": "ge2", "10": "ge10", "25": "ge25" },
              "columns": {
                "projectNo": "",
                "sampleName": "sampleNo",
                "seriesDate": "",
                "containers": "",
                "volume": "",
                "dilution": "",
                "samples": ""
              }
            }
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

    // ── 蛋白含量（Lunatic xlsx） ──────────────────────────────────

    /// <summary>蛋白含量记录模板编码。</summary>
    public const string ProteinTemplateCode = "PROTEIN_CONTENT";

    /// <summary>蛋白含量提取规则编码。</summary>
    public const string ProteinRuleCode = "protein_lunatic";

    public const int ProteinVersion = 1;

    public const string ProteinTemplateName = "蛋白含量测定记录（Lunatic）";

    public const string ProteinRuleName = "蛋白含量（Lunatic xlsx 报告）";

    /// <summary>
    /// 蛋白含量记录的表单定义。
    ///
    /// 与 PDF 类记录的区别只在**数据来源**：报告是 xlsx，由 <c>XlsxTextReader</c>
    /// 拍平成制表符分隔的文本后走同一套行式规则。表格列 key 与规则 columns 一一对应。
    ///
    /// 逐孔明细而不是"每样品一行"：三复孔各自的浓度是原始数据，
    /// 组平均与 RSD 是派生值（仪器给的），两者都要留 —— 审核时要能复算。
    /// </summary>
    public const string ProteinTemplateSchema = """
    {
      "title": "蛋白含量测定记录（Lunatic）",
      "sections": [
        {
          "key": "basic",
          "title": "实验信息",
          "fields": [
            { "key": "experimentName", "label": "实验名称", "type": "text", "required": true, "placeholder": "如 QLS2409" },
            { "key": "testDate", "label": "实验日期", "type": "text", "placeholder": "如 15/10/2025 10:07:50（日月年）" },
            { "key": "instrument", "label": "仪器编号", "type": "text", "placeholder": "如 401072" },
            { "key": "operator", "label": "操作人", "type": "text" },
            { "key": "plateType", "label": "板类型", "type": "text" }
          ]
        },
        {
          "key": "results",
          "title": "逐孔测定结果",
          "fields": [
            {
              "key": "items",
              "label": "逐孔明细",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "每个检测孔一行；同一样品组的多复孔共享一个组平均值与 RSD",
              "columns": [
                { "key": "plate", "label": "板号", "type": "text" },
                { "key": "position", "label": "孔位", "type": "text" },
                { "key": "sampleName", "label": "样品名称", "type": "text" },
                { "key": "sampleGroup", "label": "样品组", "type": "text" },
                { "key": "a280", "label": "A280", "type": "number" },
                { "key": "concentration", "label": "浓度", "type": "number", "unit": "mg/ml" },
                { "key": "average", "label": "组平均", "type": "number", "unit": "mg/ml" },
                { "key": "rsd", "label": "RSD", "type": "number", "unit": "%" }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "结论与签署",
          "fields": [
            { "key": "result", "label": "总体结论", "type": "select", "options": [ "符合规定", "不符合规定" ] },
            { "key": "analyst", "label": "检验人", "type": "text" },
            { "key": "reviewer", "label": "复核人", "type": "text" },
            { "key": "remark", "label": "备注", "type": "textarea", "maxLength": 1000 }
          ]
        }
      ]
    }
    """;

    /// <summary>
    /// 蛋白含量提取规则。
    ///
    /// 输入是 <see cref="XlsxTextReader"/> 拍平后的文本：一行一个表格行，单元格以
    /// 制表符分隔（JSON 里写作 <c>\\t</c>）。因此 rowPattern 用 <c>\t</c> 而不是
    /// <c>\s+</c> —— 用空白类会把"样品名称里带空格"的样品切错列。
    ///
    /// 两处刻意取舍：
    /// 1. 跳过 Blank 孔（<c>(?!Blank\t)</c>）：空白孔不是测定结果，列进来只会让人以为
    ///    有一行数据缺失；
    /// 2. 日期按**原文**保留（dd/MM/yyyy）：报表用日月年，转成 Date 会引入
    ///    "10/12 是几月" 的歧义，交给检验人核对更安全。
    /// </summary>
    public const string ProteinRule = """
    {
      "templateCode": "PROTEIN_CONTENT",
      "version": 1,
      "targets": [
        {
          "field": "items",
          "label": "逐孔明细",
          "kind": "table",
          "extractors": [
            {
              "type": "tableRows",
              "minRows": 1,
              "rowPattern": "^Plate (?<plate>\\d+)\\t(?<position>[A-H]\\d{1,2})\\t(?<sampleName>(?!Blank\\t)[^\\t]+)\\t(?<sampleGroup>[^\\t]*)\\t[^\\t]*\\t(?<a280>[^\\t]*)\\t(?<concentration>[^\\t]*)\\t(?<average>[^\\t]*)\\t(?<rsd>[^\\t]*)\\t",
              "columns": {
                "plate": "plate",
                "position": "position",
                "sampleName": "sampleName",
                "sampleGroup": "sampleGroup",
                "a280": "a280",
                "concentration": "concentration",
                "average": "average",
                "rsd": "rsd"
              }
            }
          ]
        },
        {
          "field": "experimentName",
          "label": "实验名称",
          "extractors": [
            { "type": "labelValue", "labels": [ "Experiment name" ], "takeNextLine": false }
          ]
        },
        {
          "field": "testDate",
          "label": "实验日期",
          "extractors": [
            { "type": "labelValue", "labels": [ "Date" ], "takeNextLine": false }
          ]
        },
        {
          "field": "instrument",
          "label": "仪器编号",
          "extractors": [
            { "type": "labelValue", "labels": [ "Instrument" ], "takeNextLine": false }
          ]
        },
        {
          "field": "operator",
          "label": "操作人",
          "extractors": [
            { "type": "labelValue", "labels": [ "Test performed by" ], "takeNextLine": false }
          ]
        },
        {
          "field": "plateType",
          "label": "板类型",
          "extractors": [
            { "type": "labelValue", "labels": [ "Plate type" ], "takeNextLine": false }
          ]
        }
      ]
    }
    """;

    // ── N 糖谱（Empower UPLC） ────────────────────────────────────

    /// <summary>N 糖谱记录模板编码。</summary>
    public const string GlycanTemplateCode = "N_GLYCAN_PROFILE";

    /// <summary>N 糖谱提取规则编码。</summary>
    public const string GlycanRuleCode = "n_glycan_empower";

    public const int GlycanVersion = 1;

    public const string GlycanTemplateName = "N 糖谱分析记录（UPLC）";

    public const string GlycanRuleName = "N 糖谱（Empower 峰表）";

    /// <summary>
    /// N 糖谱记录的表单定义。
    ///
    /// 一份 PDF 常含多个样品（每个样品一段峰表），落库口径仍是「一份文件一条记录」：
    /// 样品名进表格列，而不是拆成多条记录 —— 同一次进样序列本来就是一张原始数据。
    ///
    /// 未命名峰不逐个列：业务关心的是"各糖型占比 + 其余占多少"，
    /// 几十个无名峰列进表格只会淹没结论。规则会为每个样品追加一行「未命名峰合计」。
    /// </summary>
    public const string GlycanTemplateSchema = """
    {
      "title": "N 糖谱分析记录（UPLC）",
      "sections": [
        {
          "key": "basic",
          "title": "分析信息",
          "fields": [
            { "key": "sampleSetName", "label": "样品集名称", "type": "text", "placeholder": "如 N Glycan UPLC 20240412" },
            { "key": "acqMethod", "label": "采集方法", "type": "text", "placeholder": "如 N Glycan UPLCTwo" },
            { "key": "processingMethod", "label": "处理方法", "type": "text" },
            { "key": "operator", "label": "操作人", "type": "text" },
            { "key": "acquiredAt", "label": "采集时间", "type": "text", "placeholder": "如 4/13/2024 12:19:48 PM CST" },
            { "key": "injectionVolume", "label": "进样体积", "type": "text", "placeholder": "如 10.00 ul" }
          ]
        },
        {
          "key": "results",
          "title": "糖型峰结果",
          "fields": [
            {
              "key": "items",
              "label": "逐峰结果",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "每个样品的每个命名糖型一行；末尾追加「未命名峰合计」一行",
              "columns": [
                { "key": "sampleName", "label": "样品名称", "type": "text" },
                { "key": "peakName", "label": "糖型", "type": "text" },
                { "key": "rt", "label": "保留时间(min)", "type": "number" },
                { "key": "area", "label": "峰面积", "type": "number" },
                { "key": "areaPct", "label": "占比", "type": "number", "unit": "%" }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "结论与签署",
          "fields": [
            { "key": "result", "label": "总体结论", "type": "select", "options": [ "符合规定", "不符合规定" ] },
            { "key": "analyst", "label": "检验人", "type": "text" },
            { "key": "reviewer", "label": "复核人", "type": "text" },
            { "key": "remark", "label": "备注", "type": "textarea", "maxLength": 1000 }
          ]
        }
      ]
    }
    """;

    /// <summary>
    /// N 糖谱提取规则。
    ///
    /// 峰表是双栏并排的，抽取器按"数字三元组 + 前面的词是不是糖型名"识别，
    /// 细节见 <see cref="NamedPeaksExtractor"/>。这里只配置口径：
    /// 样品名以 "Sample Name:" 开头，样本信息行以 "Acquired By:" 收尾
    /// （两者在同一行，不截断会把操作人拼进样品名）。
    /// </summary>
    public const string GlycanRule = """
    {
      "templateCode": "N_GLYCAN_PROFILE",
      "version": 1,
      "targets": [
        {
          "field": "items",
          "label": "逐峰结果",
          "kind": "table",
          "extractors": [
            {
              "type": "namedPeaks",
              "sampleLabel": "Sample Name:",
              "sampleStopLabels": [ "Acquired By:" ],
              "unnamedLabel": "未命名峰合计",
              "columns": {
                "sampleName": "sampleName",
                "peakName": "peakName",
                "rt": "rt",
                "area": "area",
                "areaPct": "areaPct"
              }
            }
          ]
        },
        {
          "field": "sampleSetName",
          "label": "样品集名称",
          "extractors": [
            { "type": "labelValue", "labels": [ "Sample Set Name" ], "takeNextLine": false }
          ]
        },
        {
          "field": "acqMethod",
          "label": "采集方法",
          "extractors": [
            { "type": "labelValue", "labels": [ "Acq. Method Set" ], "takeNextLine": false }
          ]
        },
        {
          "field": "processingMethod",
          "label": "处理方法",
          "extractors": [
            { "type": "labelValue", "labels": [ "Processing Method" ], "takeNextLine": false }
          ]
        },
        {
          "field": "operator",
          "label": "操作人",
          "extractors": [
            { "type": "labelValue", "labels": [ "Acquired By" ], "takeNextLine": false }
          ]
        },
        {
          "field": "acquiredAt",
          "label": "采集时间",
          "extractors": [
            { "type": "labelValue", "labels": [ "Date Acquired" ], "takeNextLine": false }
          ]
        },
        {
          "field": "injectionVolume",
          "label": "进样体积",
          "extractors": [
            { "type": "regex", "patterns": [ "Injection Volume:\\s*(?<v>[0-9.]+\\s*(?:ul|uL|μL|µL))" ] }
          ]
        }
      ]
    }
    """;

    // ── 糖型分析（HILIC-FLR-UPLC） ────────────────────────────────

    /// <summary>糖型分析记录模板编码（区别于 N_GLYCAN_PROFILE：那是 Empower 原始峰表）。</summary>
    public const string GlycanTypeTemplateCode = "GLYCAN_TYPE_PROFILE";

    public const string GlycanTypeTemplateName = "糖型分析记录（HILIC-FLR-UPLC）";

    /// <summary>
    /// v1 为「糖型竖排 + 3 个样品列」；v2 改为「一行一个样品」——
    /// 糖型一次可能做几十个样品，固定样品列在第 4 个样品起就用不了了。
    /// </summary>
    public const int GlycanTypeVersion = 3;

    /// <summary>
    /// 糖型分析记录的表单定义（依据《糖型模板.docx》）。
    ///
    /// 三处结构上的关键点：
    /// 1. **结果表是糖型竖排、样品横排**，所以用固定行（rowLabels）+ 若干样品列，
    ///    而不是"一行一个样品"——与纸质记录一致，审核时能直接对照图谱；
    /// 2. **派生合计用 sumrows 显式列出参与的行**：糖型归组是受监管口径
    ///    （总G糖 = G 后数字 ≥1 且 ≠ S 后数字；总非F糖 = 不含 F，允许与其他合计重复计数），
    ///    写在模板里可被审核，藏在代码里不行；
    /// 3. 系统适用性表固定 3 针 + 平均值/RSD/RSD 修约，用同一套计算行表达。
    /// </summary>
    public const string GlycanTypeTemplateSchema = """

    {
      "title": "糖型分析记录（HILIC-FLR-UPLC）",
      "sections": [
        {
          "key": "procedure",
          "title": "方法与过程",
          "fields": [
            {
              "key": "methodBlock",
              "label": "方法与仪器",
              "type": "mixed",
              "content": "一、方法：{{method}}\n二、仪器、设备及软件：Waters Acquity H-Class FLR UPLC 系统（编号：{{instrumentNo}}），真空离心浓缩仪，金属浴，溶液过滤器，Empower3 软件",
              "fields": [
                {
                  "key": "method",
                  "label": "方法",
                  "type": "select",
                  "required": true,
                  "options": [
                    "HILIC-FLR-UPLC"
                  ]
                },
                {
                  "key": "instrumentNo",
                  "label": "系统编号",
                  "type": "text"
                }
              ]
            },
            {
              "key": "step1",
              "label": "寡糖释放",
              "type": "mixed",
              "content": "1、寡糖释放：取供试品 200μg，用超纯水补足体积至 45μl，加入 10μl 10×Reaction Buffer，再加入 {{pngaseLot}} 批号 2μl PNGase F 酶，37℃ 孵育过夜，释放 N-寡糖。",
              "fields": [
                {
                  "key": "pngaseLot",
                  "label": "PNGase F 批号",
                  "type": "text"
                }
              ]
            },
            {
              "key": "releaseItems",
              "label": "寡糖释放加样表",
              "type": "table",
              "minRows": 1,
              "help": "每个样品一行；取样量按 200μg 折算",
              "columns": [
                {
                  "key": "sampleNo",
                  "label": "样品",
                  "type": "text"
                },
                {
                  "key": "concentration",
                  "label": "浓度(mg/ml)",
                  "type": "number"
                },
                {
                  "key": "sampleVolume",
                  "label": "取样量(μl)",
                  "type": "number"
                },
                {
                  "key": "waterVolume",
                  "label": "水(μl)",
                  "type": "number"
                },
                {
                  "key": "bufferVolume",
                  "label": "10×Reaction Buffer(μl)",
                  "type": "number"
                },
                {
                  "key": "enzymeVolume",
                  "label": "PNGase F 酶(μl)",
                  "type": "number"
                }
              ]
            },
            {
              "key": "step2",
              "label": "寡糖纯化",
              "type": "mixed",
              "content": "2、寡糖纯化：酶解完毕后，加入 {{ethanolVolume}} μl 预冷的乙醇，于 {{precipTemp}} ℃ 冰箱静置 {{precipHours}} 小时，低温条件下 {{centrifugeRpm}} rpm 离心 {{centrifugeMin}} min 沉淀蛋白，取上清液转移至新 EP 管中，按说明书使用真空离心浓缩仪干燥。",
              "fields": [
                {
                  "key": "ethanolVolume",
                  "label": "乙醇体积",
                  "type": "number",
                  "unit": "μl"
                },
                {
                  "key": "precipTemp",
                  "label": "静置温度",
                  "type": "number",
                  "unit": "℃"
                },
                {
                  "key": "precipHours",
                  "label": "静置时间",
                  "type": "number",
                  "unit": "h"
                },
                {
                  "key": "centrifugeRpm",
                  "label": "离心转速",
                  "type": "number",
                  "unit": "rpm"
                },
                {
                  "key": "centrifugeMin",
                  "label": "离心时间",
                  "type": "number",
                  "unit": "min"
                }
              ]
            },
            {
              "key": "step3",
              "label": "2-AB 标记",
              "type": "mixed",
              "content": "3、2-AB 标记寡糖：干燥完毕后，用 {{labelVolume}} μl 2-AB 标记溶液（批号：{{labelLot}}）充分溶解管侧壁及底部寡糖，{{labelTemp}} ℃ 避光标记 {{labelHours}} 小时。",
              "fields": [
                {
                  "key": "labelVolume",
                  "label": "标记液体积",
                  "type": "number",
                  "unit": "μl"
                },
                {
                  "key": "labelLot",
                  "label": "2-AB 批号",
                  "type": "text"
                },
                {
                  "key": "labelTemp",
                  "label": "标记温度",
                  "type": "number",
                  "unit": "℃"
                },
                {
                  "key": "labelHours",
                  "label": "标记时间",
                  "type": "number",
                  "unit": "h"
                }
              ]
            },
            {
              "key": "step4",
              "label": "标记后纯化",
              "type": "mixed",
              "content": "4、寡糖纯化：标记完毕后，待样品恢复至室温后加入 500μl 预冷的乙腈，低温条件下 {{cleanRpm}} rpm 离心 {{cleanMin}} min，吸取并弃去上清，重复此操作一次，待管内液体自然干燥后，加入 20μl 超纯水充分溶解管侧壁及底部寡糖。",
              "fields": [
                {
                  "key": "cleanRpm",
                  "label": "离心转速",
                  "type": "number",
                  "unit": "rpm"
                },
                {
                  "key": "cleanMin",
                  "label": "离心时间",
                  "type": "number",
                  "unit": "min"
                }
              ]
            },
            {
              "key": "step5",
              "label": "UPLC 条件",
              "type": "mixed",
              "content": "5、UPLC 条件\n色谱柱：ACQUITY UPLC® Glycan BEH Amide Column（130Å，1.7μm，2.1×150mm）SN：{{columnSn}}\n流动相 A：50mM 甲酸铵，pH 4.5 批号：{{mobileALot}}；流动相 B：纯乙腈 批号：{{mobileBLot}}\n柱温：60℃ ± 5℃；样品室温度：8℃ ± 5℃；进样量：10μl；检测波长：λex=330nm，λem=420nm",
              "fields": [
                {
                  "key": "columnSn",
                  "label": "色谱柱 SN",
                  "type": "text",
                  "printBlank": true
                },
                {
                  "key": "mobileALot",
                  "label": "流动相 A 批号",
                  "type": "text"
                },
                {
                  "key": "mobileBLot",
                  "label": "流动相 B 批号",
                  "type": "text"
                }
              ]
            },
            {
              "key": "gradient",
              "label": "洗脱梯度",
              "type": "table",
              "rowLabels": [
                "1",
                "2",
                "3",
                "4",
                "5",
                "6",
                "7"
              ],
              "columns": [
                {
                  "key": "time",
                  "label": "时间(min)",
                  "type": "number"
                },
                {
                  "key": "flow",
                  "label": "流速(ml/min)",
                  "type": "number"
                },
                {
                  "key": "a",
                  "label": "%A",
                  "type": "number"
                },
                {
                  "key": "b",
                  "label": "%B",
                  "type": "number"
                }
              ]
            }
          ]
        },
        {
          "key": "suitability",
          "title": "系统适用性",
          "fields": [
            {
              "key": "suitabilityNote",
              "label": "判定要求",
              "type": "mixed",
              "content": "（1）参考品 G1F 峰和 G1F' 峰之间的分离度应不低于 1.8；\n（2）前后 3 针参考品 G0F 峰保留时间的 RSD 值应不高于 4.0%，G0F 峰含量的 RSD 值应不高于 2.0%。\n系统适用性判定：{{suitabilityResult}}",
              "fields": [
                {
                  "key": "suitabilityResult",
                  "label": "系统适用性判定",
                  "type": "select",
                  "required": true,
                  "options": [
                    "符合",
                    "不符合"
                  ]
                }
              ]
            },
            {
              "key": "suitabilityItems",
              "label": "系统适用性数据",
              "type": "table",
              "rowLabels": [
                "1",
                "2",
                "3"
              ],
              "columns": [
                {
                  "key": "g0fRt",
                  "label": "G0F 峰保留时间",
                  "type": "number"
                },
                {
                  "key": "g0fPct",
                  "label": "G0F(%)",
                  "type": "number"
                },
                {
                  "key": "resolution",
                  "label": "G1F 与 G1F' 分离度",
                  "type": "number"
                }
              ],
              "computedRows": [
                {
                  "label": "平均值",
                  "op": "avg",
                  "columns": [
                    "g0fRt",
                    "g0fPct"
                  ],
                  "decimals": 3
                },
                {
                  "label": "RSD(%)",
                  "op": "rsd",
                  "columns": [
                    "g0fRt",
                    "g0fPct"
                  ],
                  "decimals": 3
                },
                {
                  "label": "RSD 修约(%)",
                  "op": "rsd",
                  "columns": [
                    "g0fRt",
                    "g0fPct"
                  ],
                  "rounding": "up",
                  "decimals": 1
                }
              ]
            }
          ]
        },
        {
          "key": "result",
          "title": "糖型结果",
          "fields": [
            {
              "key": "items",
              "label": "各糖型相对百分含量(%)",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "一行一个样品，样品数量不限；合计列按 SOP 口径自动求和（含 G2FS2 是否计入总G糖这类边界）",
              "columns": [
                {
                  "key": "sampleName",
                  "label": "样品",
                  "type": "text"
                },
                {
                  "key": "g0glcnac",
                  "label": "G0-GlcNac",
                  "type": "number"
                },
                {
                  "key": "g0fglcnac",
                  "label": "G0F-GlcNac",
                  "type": "number"
                },
                {
                  "key": "g0",
                  "label": "G0",
                  "type": "number"
                },
                {
                  "key": "g0f",
                  "label": "G0F",
                  "type": "number"
                },
                {
                  "key": "man5",
                  "label": "Man5",
                  "type": "number"
                },
                {
                  "key": "g1",
                  "label": "G1",
                  "type": "number"
                },
                {
                  "key": "g1p",
                  "label": "G1'",
                  "type": "number"
                },
                {
                  "key": "g1f",
                  "label": "G1F",
                  "type": "number"
                },
                {
                  "key": "g1fp",
                  "label": "G1F'",
                  "type": "number"
                },
                {
                  "key": "g2f",
                  "label": "G2F",
                  "type": "number"
                },
                {
                  "key": "g2fs1",
                  "label": "G2FS1",
                  "type": "number"
                },
                {
                  "key": "g2fs2",
                  "label": "G2FS2",
                  "type": "number"
                },
                {
                  "key": "others",
                  "label": "Others",
                  "type": "number"
                },
                {
                  "key": "totalMan",
                  "label": "总Man糖",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "man5"
                    ]
                  }
                },
                {
                  "key": "totalAfuc",
                  "label": "总非F糖",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "g0glcnac",
                      "g0",
                      "man5",
                      "g1",
                      "g1p"
                    ]
                  }
                },
                {
                  "key": "totalG",
                  "label": "总G糖",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "g1",
                      "g1p",
                      "g1f",
                      "g1fp",
                      "g2f",
                      "g2fs1"
                    ]
                  }
                },
                {
                  "key": "totalSA",
                  "label": "总SA糖",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "g2fs1",
                      "g2fs2"
                    ]
                  }
                },
                {
                  "key": "totalManR",
                  "label": "总Man糖（修约）",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "man5"
                    ],
                    "rounding": "half-even",
                    "decimals": 1
                  }
                },
                {
                  "key": "totalAfucR",
                  "label": "总非F糖（修约）",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "g0glcnac",
                      "g0",
                      "man5",
                      "g1",
                      "g1p"
                    ],
                    "rounding": "half-even",
                    "decimals": 1
                  }
                },
                {
                  "key": "totalGR",
                  "label": "总G糖（修约）",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "g1",
                      "g1p",
                      "g1f",
                      "g1fp",
                      "g2f",
                      "g2fs1"
                    ],
                    "rounding": "half-even",
                    "decimals": 1
                  }
                },
                {
                  "key": "totalSAR",
                  "label": "总SA糖（修约）",
                  "type": "number",
                  "computed": {
                    "op": "sumcolumns",
                    "columns": [
                      "g2fs1",
                      "g2fs2"
                    ],
                    "rounding": "half-even",
                    "decimals": 1
                  }
                }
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
              "options": [
                "符合规定",
                "不符合规定"
              ]
            },
            {
              "key": "analyst",
              "label": "检验人",
              "type": "text"
            },
            {
              "key": "reviewer",
              "label": "复核人",
              "type": "text"
            },
            {
              "key": "remark",
              "label": "备注",
              "type": "textarea",
              "maxLength": 1000
            }
          ]
        }
      ]
    }
    """;


    // ── 表达量（ProA-HPLC） ──────────────────────────────────────

    public const string ExpressionTemplateCode = "EXPRESSION_PROA";

    public const string ExpressionTemplateName = "表达量测定记录（ProA-HPLC）";

    /// <summary>v1 无 printBlank；v2 起仪器/色谱柱编号打印留白（现场手写）。</summary>
    public const int ExpressionVersion = 2;

    /// <summary>
    /// 表达量记录的表单定义（依据《表达量模板.docx》与表达量 SOP）。
    ///
    /// 模板里有四个平台变体（平台 1/2 × 参比品已有/需制备），文字与条件各不相同。
    /// 这里用**一个模板 + 两个下拉**承载：字段用 visibleWhen 挂在选择结果上，
    /// 选中哪个平台/方式就只显示对应那段规程。四个模板并存的后果是
    /// "用户建记录时选错模板"，而且同一项目的人会对不上号。
    ///
    /// 表达量列是**计算列**（外标法）：峰面积比 × 参比浓度 × 稀释倍数 × 消光比。
    /// 计算口径按 SOP 固化在模板里，不写成任意表达式——公式配错时没人看得懂错在哪。
    /// </summary>
    public const string ExpressionTemplateSchema = """

    {
      "title": "表达量测定记录（ProA-HPLC）",
      "sections": [
        {
          "key": "setup",
          "title": "平台与参比品",
          "fields": [
            {
              "key": "variantBlock",
              "label": "模板选择",
              "type": "mixed",
              "content": "平台：{{platform}}　　参比品：{{refMode}}\n参比品浓度：{{refConcentration}} mg/ml（用于表达量计算，取自参比品溶液实测值）",
              "fields": [
                {
                  "key": "platform",
                  "label": "平台",
                  "type": "select",
                  "required": true,
                  "options": [
                    "平台1",
                    "平台2"
                  ]
                },
                {
                  "key": "refMode",
                  "label": "参比品",
                  "type": "select",
                  "required": true,
                  "options": [
                    "已有参比品",
                    "需制备参比品"
                  ]
                },
                {
                  "key": "refConcentration",
                  "label": "参比品浓度",
                  "type": "number",
                  "unit": "mg/ml",
                  "required": true
                }
              ]
            },
            {
              "key": "instrumentP1",
              "label": "仪器（平台1）",
              "type": "mixed",
              "visibleWhen": {
                "field": "platform",
                "in": [
                  "平台1"
                ]
              },
              "content": "一、方法：ProA-HPLC\n二、仪器、设备及软件：Waters e2695 HPLC 系统（编号：{{instrumentNo}}）、2489 检测器、溶液过滤器、真空泵、超声脱气机、Empower3 软件",
              "fields": [
                {
                  "key": "instrumentNo",
                  "label": "HPLC 编号",
                  "type": "text",
                  "required": true,
                  "printBlank": true
                }
              ]
            },
            {
              "key": "instrumentP2",
              "label": "仪器（平台2）",
              "type": "mixed",
              "visibleWhen": {
                "field": "platform",
                "in": [
                  "平台2"
                ]
              },
              "content": "一、方法：ProA-HPLC\n二、仪器、设备及软件：Waters e2695 HPLC 系统（编号：{{instrumentNo2}}）、2489 检测器、溶液过滤器、真空泵、超声脱气机、Empower3 软件、Little Lunatic 微量光谱分析仪（编号：{{lunaticNo}}）",
              "fields": [
                {
                  "key": "instrumentNo2",
                  "label": "HPLC 编号",
                  "type": "text",
                  "required": true,
                  "printBlank": true
                },
                {
                  "key": "lunaticNo",
                  "label": "Lunatic 编号",
                  "type": "text",
                  "required": true
                }
              ]
            }
          ]
        },
        {
          "key": "procedure",
          "title": "实验过程",
          "fields": [
            {
              "key": "step1Existing",
              "label": "参比品制备（已有参比品）",
              "type": "mixed",
              "visibleWhen": {
                "field": "refMode",
                "in": [
                  "已有参比品"
                ]
              },
              "content": "1、参比品制备：取冻存于 -20℃ 参比品（批号：{{refLot}}，{{refConcentration}} mg/ml）自然解冻，经 {{centrifugeRpm}} rpm 离心 {{centrifugeMin}} min 后取上清进样。",
              "fields": [
                {
                  "key": "refLot",
                  "label": "参比品批号",
                  "type": "text",
                  "required": true
                },
                {
                  "key": "centrifugeRpm",
                  "label": "离心转速",
                  "type": "number",
                  "unit": "rpm"
                },
                {
                  "key": "centrifugeMin",
                  "label": "离心时间",
                  "type": "number",
                  "unit": "min"
                }
              ]
            },
            {
              "key": "step1Prepare",
              "label": "参比品制备（需制备）",
              "type": "mixed",
              "visibleWhen": {
                "field": "refMode",
                "in": [
                  "需制备参比品"
                ]
              },
              "content": "1、参比品制备：取 {{refStockVolume}} μl {{refStockName}}，加入 {{refWaterVolume}} μl 超纯水，混匀，得参比品。分别取 2.2μl 超纯水及参比品加至 High Lunatic Chips 孔中，测定参比品蛋白浓度。",
              "fields": [
                {
                  "key": "refStockVolume",
                  "label": "参比品取样体积",
                  "type": "number",
                  "unit": "μl"
                },
                {
                  "key": "refStockName",
                  "label": "参比品来源",
                  "type": "text"
                },
                {
                  "key": "refWaterVolume",
                  "label": "加水量",
                  "type": "number",
                  "unit": "μl"
                }
              ]
            },
            {
              "key": "step2",
              "label": "供试品处理",
              "type": "mixed",
              "content": "2、供试品处理：样品混匀后经 {{sampleRpm}} rpm 离心 {{sampleMin}} min 取上清进样。若供试品表达量较高，可用超纯水稀释至与参比品相近浓度后测定，结果需乘以稀释倍数。",
              "fields": [
                {
                  "key": "sampleRpm",
                  "label": "离心转速",
                  "type": "number",
                  "unit": "rpm"
                },
                {
                  "key": "sampleMin",
                  "label": "离心时间",
                  "type": "number",
                  "unit": "min"
                }
              ]
            },
            {
              "key": "step3P1",
              "label": "色谱条件（平台1）",
              "type": "mixed",
              "visibleWhen": {
                "field": "platform",
                "in": [
                  "平台1"
                ]
              },
              "content": "3、色谱条件：色谱柱：POROS A20 抗体亲和柱（2.1×30mm，Thermo）编号：{{columnNo}}\n流动相：A：1× D-PBS，50mM NaCl pH7.4 批号：{{mobileALot}}；B：1× D-PBS，50mM NaCl pH2.6 批号：{{mobileBLot}}\n样品室温度：8℃；柱温箱温度：室温；进样量：20μl；检测波长：280nm",
              "fields": [
                {
                  "key": "columnNo",
                  "label": "色谱柱编号",
                  "type": "text",
                  "printBlank": true
                },
                {
                  "key": "mobileALot",
                  "label": "流动相 A 批号",
                  "type": "text"
                },
                {
                  "key": "mobileBLot",
                  "label": "流动相 B 批号",
                  "type": "text"
                }
              ]
            },
            {
              "key": "step3P2",
              "label": "色谱条件（平台2）",
              "type": "mixed",
              "visibleWhen": {
                "field": "platform",
                "in": [
                  "平台2"
                ]
              },
              "content": "3、色谱条件：色谱柱：POROS A20 抗体亲和柱（2.1×30mm，Thermo）编号：{{columnNo2}}\n流动相：A：50mM PB，150mM NaCl pH7.0 批号：{{mobileALot2}}；B：100mM 甘氨酸，150mM NaCl pH2.5 批号：{{mobileBLot2}}\n样品室温度：8℃；柱温箱温度：25℃；进样量：10μl；检测波长：280nm",
              "fields": [
                {
                  "key": "columnNo2",
                  "label": "色谱柱编号",
                  "type": "text",
                  "printBlank": true
                },
                {
                  "key": "mobileALot2",
                  "label": "流动相 A 批号",
                  "type": "text"
                },
                {
                  "key": "mobileBLot2",
                  "label": "流动相 B 批号",
                  "type": "text"
                }
              ]
            },
            {
              "key": "gradientP1",
              "label": "洗脱梯度（平台1）",
              "type": "table",
              "visibleWhen": {
                "field": "platform",
                "in": [
                  "平台1"
                ]
              },
              "rowLabels": [
                "1",
                "2",
                "3",
                "4",
                "5",
                "6",
                "7"
              ],
              "columns": [
                {
                  "key": "time",
                  "label": "时间(min)",
                  "type": "number"
                },
                {
                  "key": "flow",
                  "label": "流速(ml/min)",
                  "type": "number"
                },
                {
                  "key": "a",
                  "label": "A%",
                  "type": "number"
                },
                {
                  "key": "b",
                  "label": "B%",
                  "type": "number"
                }
              ]
            },
            {
              "key": "gradientP2",
              "label": "洗脱梯度（平台2）",
              "type": "table",
              "visibleWhen": {
                "field": "platform",
                "in": [
                  "平台2"
                ]
              },
              "rowLabels": [
                "1",
                "2",
                "3",
                "4",
                "5",
                "6",
                "7"
              ],
              "columns": [
                {
                  "key": "time",
                  "label": "时间(min)",
                  "type": "number"
                },
                {
                  "key": "flow",
                  "label": "流速(ml/min)",
                  "type": "number"
                },
                {
                  "key": "a",
                  "label": "A%",
                  "type": "number"
                },
                {
                  "key": "b",
                  "label": "B%",
                  "type": "number"
                }
              ]
            }
          ]
        },
        {
          "key": "result",
          "title": "实验结果及结论",
          "fields": [
            {
              "key": "items",
              "label": "逐样品表达量",
              "type": "table",
              "required": true,
              "minRows": 1,
              "help": "参比品行样品名以 Rf 开头（如 Rf.Std.7.895mg/ml）；表达量由公式自动计算：供试品峰面积 ÷ 参比品峰面积 × 参比浓度 × 稀释倍数 ×（参比消光系数 ÷ 供试品消光系数）",
              "columns": [
                {
                  "key": "sampleName",
                  "label": "样品名",
                  "type": "text"
                },
                {
                  "key": "extinction",
                  "label": "消光系数",
                  "type": "number"
                },
                {
                  "key": "peakArea",
                  "label": "峰面积",
                  "type": "number"
                },
                {
                  "key": "dilution",
                  "label": "稀释倍数",
                  "type": "number"
                },
                {
                  "key": "expression",
                  "label": "表达量(μg/ml)",
                  "type": "number",
                  "unit": "μg/ml",
                  "computed": {
                    "op": "externalstandard",
                    "peakArea": "peakArea",
                    "extinction": "extinction",
                    "dilution": "dilution",
                    "refColumn": "sampleName",
                    "refMatch": "^Rf",
                    "refConcentration": "refConcentration"
                  }
                }
              ]
            },
            {
              "key": "calcNote",
              "label": "计算公式",
              "type": "mixed",
              "content": "计算公式：表达量 = 参比品浓度 × 参比品消光系数 × 供试品峰面积 ÷（供试品消光系数 × 参比品峰面积）。参比品峰面积取前 3 针平均值；系统适用性要求目的峰峰面积 RSD ≤3.0%、保留时间 RSD ≤3.0%。",
              "fields": [
                {
                  "key": "systemSuitability",
                  "label": "系统适用性判定",
                  "type": "select",
                  "options": [
                    "符合",
                    "不符合"
                  ]
                }
              ]
            }
          ]
        },
        {
          "key": "conclusion",
          "title": "签署",
          "fields": [
            {
              "key": "result",
              "label": "总体结论",
              "type": "select",
              "options": [
                "符合规定",
                "不符合规定"
              ]
            },
            {
              "key": "analyst",
              "label": "检验人",
              "type": "text"
            },
            {
              "key": "reviewer",
              "label": "复核人",
              "type": "text"
            },
            {
              "key": "remark",
              "label": "备注",
              "type": "textarea",
              "maxLength": 1000
            }
          ]
        }
      ]
    }
    """;

}
