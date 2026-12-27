using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>What an administrator does not read about a student in the audit log of the IEPs.</summary>
public sealed class IepAuditTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string LeftOut = "***";

    [Fact]
    public async Task TheAuditLog_DoesNotNameTheDiagnosisThatAnObjectiveCameFrom()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        Assert.Equal(["ASD"], ObjectiveNamed(iep, "LOOKS").GetProperty("sourceDiagnoses").EnumerateArray().Select(d => Text(d, "code")));

        JsonElement[] sources = await AuditAsync(w.Ahmed, "IepObjectiveSource");

        Assert.NotEmpty(sources);
        foreach (JsonElement values in sources.Select(s => s.GetProperty("newValues")))
        {
            Assert.All(["DiagnosisId", "DiagnosisCode", "DiagnosisNameAr", "DiagnosisNameEn"], field => Assert.Equal(LeftOut, Text(values, field)));
            Assert.Equal(Id(iep), values.GetProperty("IepId").GetGuid());
        }

        // Nor once they are deleted with the Draft.
        using HttpResponseMessage deleted = await TryDeleteDraftAsync(w.Huda, iep);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        JsonElement[] gone = [.. (await AuditAsync(w.Ahmed, "IepObjectiveSource")).Where(s => Text(s, "action") == "Delete")];
        Assert.Equal(sources.Length, gone.Length);
        Assert.All(gone, s => Assert.Equal(LeftOut, Text(s.GetProperty("oldValues"), "DiagnosisNameEn")));
    }

    [Fact]
    public async Task TheAuditLog_LeavesOutWhatTheFamilyDoes_AndTheUnitThatSomebodyWrote()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryEditObjectiveAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS"), o =>
            (o["measurementType"], o["target"], o["unit"], o["direction"]) =
                ("Quantity", 3, new JsonObject { ["ar"] = "نوبة غضب", ["en"] = "tantrums" }, "LowerIsBetter")));

        JsonElement[] rows = await AuditAsync(w.Ahmed, "IepObjective");

        string all = string.Concat(rows.Select(r => r.GetRawText()));
        Assert.All(["tantrums", "نوبة غضب", "Look at him", "انظروا إليه"], text => Assert.DoesNotContain(text, all, StringComparison.Ordinal));
        Assert.Contains(rows, r => Text(r, "action") == "Update" && Text(r.GetProperty("newValues"), "UnitEn") == LeftOut);
    }
}
