using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Data;
using Dzjlb.Api.Services;
using Dzjlb.Core.Models;

namespace Dzjlb.Api.Controllers;

/// <summary>
/// 仪器台账：型号 + 编号 + 常用名 + 检测器，全公司共用，供所有模板引用。
/// </summary>
[ApiController]
[Route("api/instruments")]
public sealed class InstrumentsController(AppDbContext db) : ControllerBase
{
    private readonly AppDbContext _db = db;

    [HttpGet]
    public async Task<IReadOnlyList<InstrumentDto>> List(
        [FromQuery] string? keyword,
        [FromQuery] string? check = null,
        [FromQuery] bool includeDisabled = false,
        CancellationToken ct = default)
    {
        var query = _db.Instruments.AsNoTracking();

        if (!includeDisabled)
        {
            query = query.Where(i => i.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(i => i.Model.Contains(kw) || i.SerialNo.Contains(kw) || i.Alias.Contains(kw));
        }

        var rows = await query.OrderBy(i => i.Model).ThenBy(i => i.SerialNo).ToListAsync(ct);

        // 按检项过滤：CheckScope 为空视为通用仪器，任何检项都能用
        if (!string.IsNullOrWhiteSpace(check))
        {
            var code = check.Trim().ToUpperInvariant();
            rows = rows
                .Where(i => i.CheckScope.Length == 0 || i.CheckScope.Split(',').Contains(code))
                .ToList();
        }

        var detectors = await _db.InstrumentDetectors.AsNoTracking()
            .Where(d => d.IsActive)
            .ToListAsync(ct);

        return rows
            .Select(i => ToDto(i, detectors.Where(d => d.InstrumentId == i.Id).Select(d => d.Name).ToList()))
            .ToList();
    }

    /// <summary>供模板下拉取选项：型号 / 编号 / 常用名 / 检测器。model 用于"选型号后只列该型号编号"的联动。</summary>
    [HttpGet("options")]
    public async Task<InstrumentOptionsDto> Options(
        [FromQuery] string? check = null,
        [FromQuery] string? model = null,
        CancellationToken ct = default)
    {
        var all = await _db.Instruments.AsNoTracking()
            .Where(i => i.IsActive)
            .OrderBy(i => i.Model)
            .ThenBy(i => i.SerialNo)
            .ToListAsync(ct);

        // 空 CheckScope = 通用仪器，任何检项都能选
        var code = (check ?? string.Empty).Trim().ToUpperInvariant();
        var rows = string.IsNullOrEmpty(code)
            ? all
            : all.Where(i => i.CheckScope.Length == 0 || i.CheckScope.Split(',').Contains(code)).ToList();

        // 联动：给了型号就只返回该型号的编号；型号清单始终返回全量，方便回切
        var modelKey = (model ?? string.Empty).Trim();
        var serialRows = modelKey.Length == 0
            ? rows
            : rows.Where(r => string.Equals(r.Model, modelKey, StringComparison.OrdinalIgnoreCase)).ToList();

        var detectorNames = await _db.InstrumentDetectors.AsNoTracking()
            .Where(d => d.IsActive)
            .Select(d => d.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

        return new InstrumentOptionsDto(
            rows.Select(r => r.Model).Distinct().ToList(),
            serialRows.Select(r => r.SerialNo).Distinct().ToList(),
            rows.Where(r => r.Alias.Length > 0).Select(r => r.Alias).Distinct().ToList(),
            detectorNames);
    }

    [HttpPost]
    public async Task<ActionResult<InstrumentDto>> Create(
        [FromBody] SaveInstrumentRequest request,
        CancellationToken ct = default)
    {
        var model = Require(request.Model, "型号");
        var serial = Require(request.SerialNo, "编号");

        if (await _db.Instruments.AnyAsync(i => i.Model == model && i.SerialNo == serial, ct))
        {
            throw new ConflictException($"同型号下编号重复：{model} / {serial}");
        }

        var now = DateTime.Now;
        var instrument = new Instrument
        {
            Model = model,
            SerialNo = serial,
            Alias = request.Alias?.Trim() ?? string.Empty,
            IsActive = request.IsActive ?? true,
            Remark = request.Remark?.Trim() ?? string.Empty,
            CheckScope = NormalizeScope(request.CheckScope),
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Instruments.Add(instrument);
        await _db.SaveChangesAsync(ct);

        var names = await SyncDetectorsAsync(instrument.Id, request.Detectors, ct);

        return ToDto(instrument, names);
    }

    [HttpPut("{id:int}")]
    public async Task<InstrumentDto> Update(
        int id,
        [FromBody] SaveInstrumentRequest request,
        CancellationToken ct = default)
    {
        var instrument = await _db.Instruments.FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw new NotFoundException("仪器不存在。");

        var model = Require(request.Model, "型号");
        var serial = Require(request.SerialNo, "编号");

        if (await _db.Instruments.AnyAsync(i => i.Id != id && i.Model == model && i.SerialNo == serial, ct))
        {
            throw new ConflictException($"同型号下编号重复：{model} / {serial}");
        }

        instrument.Model = model;
        instrument.SerialNo = serial;
        instrument.Alias = request.Alias?.Trim() ?? instrument.Alias;
        instrument.IsActive = request.IsActive ?? instrument.IsActive;
        instrument.Remark = request.Remark?.Trim() ?? instrument.Remark;
        instrument.CheckScope = request.CheckScope is null
            ? instrument.CheckScope
            : NormalizeScope(request.CheckScope);
        instrument.UpdatedAt = DateTime.Now;

        await _db.SaveChangesAsync(ct);

        var names = await SyncDetectorsAsync(instrument.Id, request.Detectors, ct);

        return ToDto(instrument, names);
    }

    /// <summary>
    /// 检测器清单按"提交即最终状态"处理：新增补上，不在清单内的置为停用。
    /// 不做物理删除——历史记录里写过的检测器名一旦消失，那些记录的语义就断了。
    /// </summary>
    private async Task<List<string>> SyncDetectorsAsync(
        int instrumentId,
        IReadOnlyList<string>? names,
        CancellationToken ct)
    {
        var existing = await _db.InstrumentDetectors
            .Where(d => d.InstrumentId == instrumentId)
            .ToListAsync(ct);

        if (names is null)
        {
            return existing.Where(d => d.IsActive).Select(d => d.Name).ToList();
        }

        var wanted = names
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var name in wanted)
        {
            var row = existing.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

            if (row is null)
            {
                _db.InstrumentDetectors.Add(new InstrumentDetector
                {
                    InstrumentId = instrumentId,
                    Name = name,
                    IsActive = true,
                });
            }
            else
            {
                row.IsActive = true;
            }
        }

        foreach (var row in existing.Where(d => !wanted.Contains(d.Name, StringComparer.OrdinalIgnoreCase)))
        {
            row.IsActive = false;
        }

        await _db.SaveChangesAsync(ct);

        return wanted;
    }

    private static InstrumentDto ToDto(Instrument instrument, IReadOnlyList<string> detectors) =>
        new(instrument.Id, instrument.Model, instrument.SerialNo, instrument.Alias,
            instrument.IsActive, instrument.Remark, detectors, instrument.CheckScope);

    /// <summary>检项范围统一成大写逗号串，便于比对与导入。</summary>
    private static string NormalizeScope(string? scope) =>
        string.Join(',', (scope ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToUpperInvariant())
            .Distinct());

    private static string Require(string? value, string name)
    {
        var text = value?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            throw new BadRequestException($"{name}不能为空。");
        }

        return text;
    }
}

public sealed record InstrumentDto(
    int Id, string Model, string SerialNo, string Alias, bool IsActive, string Remark,
    IReadOnlyList<string> Detectors, string CheckScope);

public sealed record InstrumentOptionsDto(
    IReadOnlyList<string> Models,
    IReadOnlyList<string> SerialNos,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Detectors);

public sealed record SaveInstrumentRequest(
    string? Model, string? SerialNo, bool? IsActive, string? Remark,
    string? Alias, IReadOnlyList<string>? Detectors, string? CheckScope);
