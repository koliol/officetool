using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Dzjlb.Api.Services;

namespace Dzjlb.Api.Controllers;

/// <summary>
/// 项目常用信息（数据库 → 项目信息）。
/// 列可扩展：消光系数、密度是初始两列，后续加列走 /fields，不用改表结构。
/// </summary>
[ApiController]
[Route("api/project-info")]
public sealed class ProjectInfoController(ProjectInfoService info) : ControllerBase
{
    private readonly ProjectInfoService _info = info;

    [HttpGet]
    public Task<ProjectInfoMatrix> Get(CancellationToken ct) => _info.GetMatrixAsync(ct);

    [HttpPost("fields")]
    public Task<ProjectInfoFieldDto> CreateField(
        [FromBody] SaveProjectInfoFieldRequest request,
        CancellationToken ct) =>
        _info.CreateFieldAsync(request, ct);

    [HttpPut("{projectId:int}")]
    public async Task<IActionResult> Save(
        int projectId,
        [FromBody] SaveProjectInfoValuesRequest request,
        CancellationToken ct)
    {
        await _info.SaveValuesAsync(projectId, request.Values ?? new Dictionary<string, string?>(), ct);
        return NoContent();
    }

    [HttpPost("import")]
    public Task<ProjectInfoImportResult> Import([FromBody] JsonElement body, CancellationToken ct) =>
        _info.ImportAsync(body, ct);
}

public sealed record SaveProjectInfoValuesRequest(Dictionary<string, string?>? Values);
