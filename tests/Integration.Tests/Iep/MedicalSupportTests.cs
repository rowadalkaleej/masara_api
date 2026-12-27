using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 80: the two medical texts of an IEP and who reads which.</summary>
public sealed class MedicalSupportTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string Note = "حساسية من الفول السوداني";
    private const string Medication = "METHYL-TEST 5 mg";

    [Fact]
    public async Task TheNote_IsForEveryReader_AndTheMedicationsAreLeftOutForWhoMayNotReadThem()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        JsonElement iep = await DraftAsync(w);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        HttpClient[] mayRead = [w.Huda, w.Layla, w.Mohamed, sara];
        HttpClient[] mayNot = [rami, coordinator, w.Ahmed];

        // Without anything written: a text that is not there for who may read it, and no field for the others.
        await AssertMedicationsAsync(null);

        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = Note }));
        await ReadAsync(TryPutAsync(w.Layla, iep, "medical-support/medications", new { text = $" {Medication} " }));

        foreach (HttpClient reader in mayRead.Concat(mayNot))
        {
            Assert.Equal(Note, Text(Medical(await OnlyIepAsync(reader, w.Student)), "staffNote"));
        }

        await AssertMedicationsAsync(Medication);

        async Task AssertMedicationsAsync(string? expected)
        {
            foreach (HttpClient reader in mayRead)
            {
                Assert.Equal(expected, Text(Medical(await OnlyIepAsync(reader, w.Student)).GetProperty("medications"), "text"));
            }

            foreach (HttpClient reader in mayNot)
            {
                JsonElement read = await OnlyIepAsync(reader, w.Student);
                Assert.False(Medical(read).TryGetProperty("medications", out _));
                Assert.DoesNotContain("METHYL", read.GetRawText(), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task TheMedications_DoNotLeakThroughTheHistory_TheAuditLog_AnEventOrANotification()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        using HttpClient admin = await AdminAsync();
        JsonElement iep = await DraftAsync(w);
        await JoinCareTeamAsync(w.World, "rami@masara.test");
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = Note }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = Medication }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = $"{Medication} twice" }));
        await DrainOutboxAsync();

        // The history says that they changed, to who may read them too, and nothing else.
        foreach (HttpClient reader in new[] { rami, w.Huda })
        {
            JsonElement[] history = await HistoryAsync(reader, iep);
            Assert.Equal(["MedicationsChanged", "MedicationsChanged", "StaffMedicalNoteChanged", "Created"], history.Select(h => Text(h, "kind")));
            Assert.All(history.Take(2), h => Assert.Empty(h.GetProperty("changes").EnumerateArray()));
            Assert.Equal([("staffNote", null, Note)], ChangesOf(history[2]));
            Assert.All(history, h => Assert.DoesNotContain("METHYL", h.GetRawText(), StringComparison.Ordinal));
        }

        JsonElement[] audit = await AuditAsync(admin, "MedicalSupport", Id(iep));
        Assert.NotEmpty(audit);
        Assert.All(audit, a =>
        {
            Assert.DoesNotContain("METHYL", a.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain(Note, a.GetRawText(), StringComparison.Ordinal);
        });
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where content::text like '%METHYL%'"));
        JsonElement[] told = await ToldAsync(rami, ServiceEditedKey);
        Assert.Equal(3, told.Length);
        Assert.All(told, t => Assert.DoesNotContain("METHYL", t.GetRawText(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyASupervisorWritesThem_AndAnEmptyTextTakesThemAway()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        (HttpMethod, string, object?)[] requests =
            [(HttpMethod.Put, "medical-support/staff-note", new { text = "أ" }), (HttpMethod.Put, "medical-support/medications", new { text = "أ" })];
        await AssertOnlySupervisorsAsync(w, iep, requests);

        foreach (string part in new[] { "medical-support/staff-note", "medical-support/medications" })
        {
            await AssertInvalidAsync(TryPutAsync(w.Huda, iep, part, new { text = new string('a', 2001) }), "text");

            // Nothing before and nothing now is no edit.
            await ReadAsync(TryPutAsync(w.Huda, iep, part, new { text = " " }));
            await ReadAsync(TryPutAsync(w.Huda, iep, part, new { text = Note }));
            await ReadAsync(TryPutAsync(w.Huda, iep, part, new { text = "" }));
        }

        JsonElement medical = Medical(await OnlyIepAsync(w.Huda, w.Student));
        Assert.True(IsNull(medical, "staffNote"));
        Assert.True(IsNull(medical.GetProperty("medications"), "text"));
        Assert.Equal(5, (await HistoryAsync(w.Huda, iep)).Length);

        await SetStatusAsync(Id(iep), "Cancelled");
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = "أ" }));
    }
}
