using System.Text.Json;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharedKernel;

namespace BuildingBlocks.UnitTests;

public class ProblemDetailsTests
{
    [Fact]
    public async Task DomainError_IsProblemDetailsWithStableCode()
    {
        JsonElement body = await ExecuteAsync(Result.Failure(Error.Conflict("organization.branch.code_taken", "Branch code is already in use.")));

        Assert.Equal(409, body.GetProperty("status").GetInt32());
        Assert.Equal("organization.branch.code_taken", body.GetProperty("code").GetString());
        Assert.Equal("https://masara.app/errors/organization.branch.code_taken", body.GetProperty("type").GetString());
        Assert.Equal("Branch code is already in use.", body.GetProperty("detail").GetString());
        Assert.True(body.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task ValidationError_ListsEachFieldWithItsCode()
    {
        ValidationError error = new([
            new FieldError("nameAr", "validation.required", "Arabic name is required."),
            new FieldError("code", "organization.branch.code_format", "Bad code."),
        ]);

        JsonElement body = await ExecuteAsync(Result.Failure(error));

        Assert.Equal(400, body.GetProperty("status").GetInt32());
        Assert.Equal("validation.failed", body.GetProperty("code").GetString());
        JsonElement[] errors = [.. body.GetProperty("errors").EnumerateArray()];
        Assert.Equal(2, errors.Length);
        Assert.Equal("nameAr", errors[0].GetProperty("field").GetString());
        Assert.Equal("validation.required", errors[0].GetProperty("code").GetString());
        Assert.Equal("organization.branch.code_format", errors[1].GetProperty("code").GetString());
    }

    private static async Task<JsonElement> ExecuteAsync(Result failure)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddProblemDetails();
        DefaultHttpContext http = new() { RequestServices = services.BuildServiceProvider() };
        using MemoryStream body = new();
        http.Response.Body = body;

        await failure.ToProblem().ExecuteAsync(http);

        body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(body);
        return document.RootElement.Clone();
    }
}
