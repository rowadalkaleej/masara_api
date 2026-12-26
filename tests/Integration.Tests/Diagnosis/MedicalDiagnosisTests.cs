using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>masara_docs issue 67: a Supervisor records the medical diagnoses of a student and the three facts kept once
/// for the student.</summary>
public sealed class MedicalDiagnosisTests(ApiFactory factory) : DiagnosisTestBase(factory)
{
    [Fact]
    public async Task ASupervisor_AddsAMedicalDiagnosis_WithOnlyTheDiagnosis_AndItIsCurrentAtOnce()
    {
        using DiagnosisWorld w = await WorldAsync();

        JsonElement added = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });

        JsonElement page = await PageAsync(w.Huda, w.Student);
        JsonElement record = Assert.Single(Records(page));
        Assert.Equal(Id(added), Id(record));
        Assert.Equal((w.Catalog.Autism, "ASD", "اضطراب طيف التوحد", "Autism spectrum disorder"), Name(record, "diagnosis"));
        Assert.Equal((w.Catalog.Developmental, "DEV", "اضطرابات النمو", "Developmental disorders"), Name(record, "category"));
        Assert.Equal("Current", Text(record, "state"));
        Assert.Equal("huda", Text(record.GetProperty("enteredBy"), "fullName"));
        Assert.InRange(record.GetProperty("enteredAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
        foreach (string empty in new[]
        {
            "subtype", "severity", "reportCode", "diagnosedOn", "bodyType", "bodyName", "professionalName", "reportNumber", "reportDate",
            "recommendations", "notes", "noLongerAppliesBy", "noLongerAppliesAt",
        })
        {
            Assert.Equal(JsonValueKind.Null, record.GetProperty(empty).ValueKind);
        }

        Assert.Equal(w.Student, Id(page.GetProperty("student")));
        Assert.True(page.GetProperty("canEdit").GetBoolean());
    }

    [Fact]
    public async Task ARecord_KeepsEveryFieldOfTheForm_AndNoOther()
    {
        using DiagnosisWorld w = await WorldAsync();

        await AddAsync(w.Huda, w.Student, new
        {
            diagnosisId = w.Catalog.Autism,
            subtypeCode = "CLASSIC",
            severity = "Moderate",
            reportCode = "كما ورد: F84.0 / 6A02",
            diagnosedOn = "2025-03-01",
            bodyType = "GovernmentHospital",
            bodyName = "مستشفى تجريبي",
            professionalName = "د. تجريبي",
            reportNumber = "R-15",
            reportDate = "2025-03-09",
            recommendations = "جلسات نطق",
            notes = "نسخة من ولي الأمر",
            // None of these is on the form.
            category = "Sensory impairments",
            categoryId = w.Catalog.Sensory,
            isPrimary = true,
            status = "Suspected",
            state = "NoLongerApplies",
            licenceNumber = "L-1",
            reportLanguage = "ar",
            validUntil = "2027-01-01",
            reEvaluationDate = "2027-01-01",
            instruments = "ADOS-2",
            iq = 70,
        });

        JsonElement record = Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        Assert.Equal(
            "bodyName bodyType category diagnosedOn diagnosis enteredAt enteredBy files id isHiddenFromGuardian noLongerAppliesAt noLongerAppliesBy "
                + "notes professionalName recommendations report reportCode reportDate reportExpectedOn reportNumber severity state subtype version",
            string.Join(' ', record.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(("CLASSIC", "التوحد التقليدي", "Classic autism"),
            (Text(record.GetProperty("subtype"), "code"), Text(record.GetProperty("subtype"), "nameAr"), Text(record.GetProperty("subtype"), "nameEn")));
        foreach ((string field, string value) in new[]
        {
            ("severity", "Moderate"), ("reportCode", "كما ورد: F84.0 / 6A02"), ("diagnosedOn", "2025-03-01"), ("bodyType", "GovernmentHospital"),
            ("bodyName", "مستشفى تجريبي"), ("professionalName", "د. تجريبي"), ("reportNumber", "R-15"), ("reportDate", "2025-03-09"),
            ("recommendations", "جلسات نطق"), ("notes", "نسخة من ولي الأمر"), ("state", "Current"),
        })
        {
            Assert.Equal(value, Text(record, field));
        }

        Assert.Equal("DEV", Name(record, "category").Code);
    }

    [Fact]
    public async Task WithoutADiagnosis_OrWithAnInvalidField_NothingIsSaved()
    {
        using DiagnosisWorld w = await WorldAsync();
        // Tomorrow in Riyadh, three hours ahead of UTC.
        string tomorrow = DateTime.UtcNow.AddHours(3).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Guid diagnosisId = w.Catalog.Autism;

        foreach ((string field, object body) in new (string, object)[]
        {
            ("diagnosisId", new { severity = "Mild" }),
            ("severity", new { diagnosisId, severity = "Critical" }),
            ("severity", new { diagnosisId, severity = "1" }),
            ("bodyType", new { diagnosisId, bodyType = "Clinic" }),
            ("diagnosedOn", new { diagnosisId, diagnosedOn = tomorrow }),
            ("reportDate", new { diagnosisId, reportDate = tomorrow }),
            ("reportCode", new { diagnosisId, reportCode = new string('x', 101) }),
            ("bodyName", new { diagnosisId, bodyName = new string('x', 201) }),
            ("professionalName", new { diagnosisId, professionalName = new string('x', 201) }),
            ("reportNumber", new { diagnosisId, reportNumber = new string('x', 101) }),
            ("recommendations", new { diagnosisId, recommendations = new string('x', 4001) }),
            ("notes", new { diagnosisId, notes = new string('x', 4001) }),
        })
        {
            JsonElement refused = await SendAsync(w.Huda, HttpMethod.Post, RecordsOf(w.Student), body, HttpStatusCode.BadRequest);
            Assert.Equal(field, Text(Assert.Single(refused.GetProperty("errors").EnumerateArray()), "field"));
        }

        Assert.Empty(Records(await PageAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task AtOneInTheMorningInRiyadh_TodayIsTheDateOfTheSchool_NotTheOneOfUtc()
    {
        // 22:00 of the day before in UTC.
        DateTime inRiyadh = DateTime.UtcNow.AddHours(3);
        Factory.Clock.Advance(inRiyadh.Date.AddDays(1).AddHours(1) - inRiyadh);
        string today = inRiyadh.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string tomorrow = inRiyadh.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using DiagnosisWorld w = await WorldAsync();

        JsonElement added = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism, diagnosedOn = today, reportDate = today });

        Assert.Equal((today, today), (Text(added, "diagnosedOn"), Text(added, "reportDate")));
        JsonElement refused = await SendAsync(w.Huda, HttpMethod.Post, RecordsOf(w.Student),
            new { diagnosisId = w.Catalog.Autism, diagnosedOn = tomorrow }, HttpStatusCode.BadRequest);
        Assert.Equal("diagnosedOn", Text(Assert.Single(refused.GetProperty("errors").EnumerateArray()), "field"));
    }

    [Fact]
    public async Task SeverityAsWritten_IsOneOfFive()
    {
        using DiagnosisWorld w = await WorldAsync();

        foreach (string severity in new[] { "Mild", "Moderate", "Severe", "Profound", "NotStated" })
        {
            Assert.Equal(severity, Text(await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Adhd, severity }), "severity"));
        }
    }

    [Fact]
    public async Task ASubtypeOfAnotherDiagnosis_AndADiagnosisTheCatalogDoesNotOffer_AreRefused()
    {
        using DiagnosisWorld w = await WorldAsync();
        Task<HttpResponseMessage> Send(object body) => SendVersionedAsync(w.Huda, HttpMethod.Post, RecordsOf(w.Student), body, null);

        foreach ((Guid diagnosisId, string subtypeCode) in new[] { (w.Catalog.Autism, "CONDUCTIVE"), (w.Catalog.Adhd, "CLASSIC") })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_diagnoses.subtype_not_of_diagnosis", Send(new { diagnosisId, subtypeCode }));
        }

        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/medical-diagnoses/{w.Catalog.Adhd}/deactivate", null, HttpStatusCode.OK);
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/medical-categories/{w.Catalog.Sensory}/deactivate", null, HttpStatusCode.OK);
        foreach (Guid diagnosisId in new[] { Guid.Empty, Guid.CreateVersion7(), w.Catalog.Developmental, w.Catalog.Adhd, w.Catalog.HearingLoss })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_diagnoses.diagnosis_not_offered", Send(new { diagnosisId }));
        }

        Assert.Empty(Records(await PageAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task ANewReport_IsANewRecord_AndTheOldOneStaysMarkedNoLongerApplies()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement old = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Adhd });
        JsonElement report = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        JsonElement hearing = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.HearingLoss });

        HttpResponseMessage marked = await MarkAsync(w.Layla, old);

        Assert.Equal(HttpStatusCode.OK, marked.StatusCode);
        JsonElement answer = await marked.ReadAsync<JsonElement>();
        Assert.Equal($"\"{Version(answer)}\"", marked.Headers.ETag!.Tag);
        JsonElement[] records = Records(await PageAsync(w.Huda, w.Student));
        Assert.Equal([Id(hearing), Id(report), Id(old)], records.Select(Id));
        Assert.Equal(["Current", "Current", "NoLongerApplies"], records.Select(r => Text(r, "state")));
        Assert.Equal("huda", Text(records[2].GetProperty("enteredBy"), "fullName"));
        Assert.Equal("layla", Text(records[2].GetProperty("noLongerAppliesBy"), "fullName"));
        Assert.NotEqual(JsonValueKind.Null, records[2].GetProperty("noLongerAppliesAt").ValueKind);
        Assert.Equal(Version(records[2]), Version(answer));

        // It is marked once, whatever version the client knows.
        const string already = "diagnosis.medical_diagnoses.already_no_longer_applies";
        await AssertRefusedAsync(HttpStatusCode.Conflict, already, MarkAsync(w.Huda, old));
        await AssertRefusedAsync(HttpStatusCode.Conflict, already, MarkAsync(w.Huda, answer));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "common.concurrency_conflict",
            SendVersionedAsync(w.Huda, HttpMethod.Post, Marking(Id(report)), null, Version(report) + 1));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found",
            SendVersionedAsync(w.Huda, HttpMethod.Post, Marking(Guid.CreateVersion7()), null, null));

        // Neither edited nor deleted nor primary.
        foreach ((HttpMethod method, string url) in new[]
        {
            (HttpMethod.Delete, $"{Diagnosis}/medical-diagnoses/{Id(report)}"), (HttpMethod.Put, $"{Diagnosis}/medical-diagnoses/{Id(report)}"),
            (HttpMethod.Post, $"{Diagnosis}/medical-diagnoses/{Id(report)}/primary"),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendVersionedAsync(w.Huda, method, url, new { }, null)).StatusCode);
        }

        Assert.Equal(["Current", "Current", "NoLongerApplies"], Records(await PageAsync(w.Huda, w.Student)).Select(r => Text(r, "state")));
    }

    [Fact]
    public async Task TheHeadSupervisor_AddsInAnyBranch()
    {
        using DiagnosisWorld w = await WorldAsync();
        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000002");

        foreach (Guid student in new[] { w.Student, inJeddah })
        {
            await AddAsync(w.Layla, student, new { diagnosisId = w.Catalog.Autism });
            JsonElement page = await PageAsync(w.Layla, student);
            Assert.Single(Records(page));
            Assert.True(page.GetProperty("canEdit").GetBoolean());
        }
    }

    [Fact]
    public async Task TheHigherRoles_ReadTheirBranchOrAll_AndChangeNothing()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        Guid inJeddah = await RegisterAsync(w.Ahmed, Jeddah, "1800000002");
        JsonElement jeddahs = await AddAsync(w.Omar, inJeddah, new { diagnosisId = w.Catalog.Autism });
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);

        foreach (HttpClient reader in new[] { sara, nora, w.Ahmed })
        {
            JsonElement page = await PageAsync(reader, w.Student);
            Assert.Equal(Id(record), Id(Assert.Single(Records(page))));
            Assert.False(page.GetProperty("canEdit").GetBoolean());

            const string supervisorOnly = "diagnosis.medical_diagnoses.supervisor_only";
            await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly,
                SendVersionedAsync(reader, HttpMethod.Post, RecordsOf(w.Student), new { diagnosisId = w.Catalog.Autism }, null));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, supervisorOnly, MarkAsync(reader, record));
        }

        foreach (HttpClient ofRiyadh in new[] { sara, nora })
        {
            await AssertHiddenAsync(ofRiyadh, inJeddah, jeddahs, w.Catalog.Autism);
        }

        Assert.Single(Records(await PageAsync(w.Ahmed, inJeddah)));
        Assert.Equal("Current", Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "state"));
    }

    [Fact]
    public async Task ADeactivatedBranch_IsOutOfReachOfItsStaff_AndTheOrganizationAdministratorStillReads()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        using HttpClient sara = await SaraAsync();
        await SendAsync(w.Ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        foreach (HttpClient ofRiyadh in new[] { w.Huda, sara })
        {
            ofRiyadh.WorkIn(null);
            await AssertHiddenAsync(ofRiyadh, w.Student, record, w.Catalog.Autism);
        }

        Assert.Single(Records(await PageAsync(w.Ahmed, w.Student)));
    }
    [Fact]
    public async Task ForEveryoneElse_TheStudentsDiagnosisDoesNotExist()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient admin = await AdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        foreach (HttpClient outsider in new[] { w.Omar, teacher, mohamed, admin, guardian })
        {
            await AssertHiddenAsync(outsider, w.Student, record, w.Catalog.Autism);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().GetAsync(TestApi.Url(RecordsOf(w.Student)))).StatusCode);
        await AssertHiddenAsync(w.Ahmed, Guid.CreateVersion7(), null, w.Catalog.Autism);
        Assert.Equal("Current", Text(Assert.Single(Records(await PageAsync(w.Huda, w.Student))), "state"));
    }

    [Fact]
    public async Task AGuardianWhoIsAlsoStaff_ReadsOnlyWhatTheStaffRoleReads()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await CreateUserAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        await CreateUserAsync(w.Ahmed, "manal", BranchManager, Jeddah);

        // The Parent role reaches every branch, the student's too; it opens nothing here.
        foreach ((string name, Guid branch) in new[] { ("omar", Jeddah), ("manal", Jeddah), ("teacher", Riyadh) })
        {
            Guid user = await Factory.UserIdAsync($"{name}@masara.test");
            await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/parents",
                new { userId = user, link = new { relation = "Uncle", hasAccess = true } }, HttpStatusCode.Created);
            using HttpClient client = name == "omar"
                ? await Factory.SignInAsync("omar@masara.test", NewPassword, branch)
                : await SignInNewUserAsync(name, branch);
            await SendAsync(client, HttpMethod.Get, "/api/v1/students/my-children", null, HttpStatusCode.OK);
            await AssertHiddenAsync(client, w.Student, record, w.Catalog.Autism);
            client.WorkIn(Riyadh);
            await AssertHiddenAsync(client, w.Student, record, w.Catalog.Autism);
        }
    }

    [Fact]
    public async Task TheStudentLevelFacts_AreSavedOnceForTheStudent_AndNotOnEachRecord()
    {
        using DiagnosisWorld w = await WorldAsync();
        await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        JsonElement none = (await PageAsync(w.Huda, w.Student)).GetProperty("facts");
        Assert.All(none.EnumerateObject(), p => Assert.Equal(JsonValueKind.Null, p.Value.ValueKind));

        HttpResponseMessage first = await SaveFactsAsync(w.Huda, w.Student,
            new { noorCategory = "توحد", disabilityCardNumber = "C-100", disabilityCardExpiry = "2030-05-01", familyHistory = "نعم" }, null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        JsonElement page = await PageAsync(w.Huda, w.Student);
        JsonElement facts = page.GetProperty("facts");
        Assert.Equal($"\"{Version(facts)}\"", first.Headers.ETag!.Tag);
        Assert.Equal("disabilityCardExpiry disabilityCardNumber noorCategory updatedAt updatedBy version",
            string.Join(' ', facts.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(("توحد", "C-100", "2030-05-01"),
            (Text(facts, "noorCategory"), Text(facts, "disabilityCardNumber"), Text(facts, "disabilityCardExpiry")));
        Assert.Equal("huda", Text(facts.GetProperty("updatedBy"), "fullName"));
        JsonElement record = Assert.Single(Records(page));
        Assert.DoesNotContain(record.EnumerateObject(), p => p.Name is "noorCategory" or "disabilityCardNumber" or "disabilityCardExpiry");

        // The Head Supervisor changes them: what is left out or blank is emptied.
        Assert.Equal(HttpStatusCode.OK, (await SaveFactsAsync(w.Layla, w.Student, new { noorCategory = "  ", disabilityCardNumber = "C-200" }, Version(facts))).StatusCode);
        JsonElement changed = (await PageAsync(w.Huda, w.Student)).GetProperty("facts");
        Assert.Equal((null, "C-200", null), (Text(changed, "noorCategory"), Text(changed, "disabilityCardNumber"), Text(changed, "disabilityCardExpiry")));
        Assert.Equal("layla", Text(changed.GetProperty("updatedBy"), "fullName"));
    }

    [Fact]
    public async Task TheFacts_AreNotOverwrittenByAStaleSave_NorByAnInvalidOne()
    {
        using DiagnosisWorld w = await WorldAsync();
        const string conflict = "common.concurrency_conflict";
        await AssertRefusedAsync(HttpStatusCode.Conflict, conflict, SaveFactsAsync(w.Huda, w.Student, new { noorCategory = "أ" }, 1));

        // Both opened the page before anything was saved, and the other one commits first.
        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            """
            insert into diagnosis.student_facts ("StudentId", "NoorCategory", "UpdatedBy", "UpdatedAt")
            select @student, 'توحد', "Id", now() from identity.users where "Email" = 'layla@masara.test'
            """,
            [("student", w.Student)],
            () => SaveFactsAsync(w.Huda, w.Student, new { noorCategory = "أ" }, null));
        await AssertRefusedAsync(HttpStatusCode.Conflict, conflict, Task.FromResult(late));
        await AssertRefusedAsync(HttpStatusCode.Conflict, conflict, SaveFactsAsync(w.Huda, w.Student, new { noorCategory = "أ" }, null));

        uint version = Version((await PageAsync(w.Huda, w.Student)).GetProperty("facts"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, conflict, SaveFactsAsync(w.Huda, w.Student, new { noorCategory = "أ" }, version + 1));
        foreach (object tooLong in new object[] { new { noorCategory = new string('x', 201) }, new { disabilityCardNumber = new string('x', 51) } })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "validation.failed", SaveFactsAsync(w.Huda, w.Student, tooLong, version));
        }

        Assert.Equal("توحد", Text((await PageAsync(w.Huda, w.Student)).GetProperty("facts"), "noorCategory"));
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_SavesTheFacts()
    {
        using DiagnosisWorld w = await WorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(w.Ahmed, "nora", AcademicCoordinator, Riyadh);
        using HttpClient teacher = await StaffAsync(w.Ahmed, "teacher", "teacher", Riyadh);
        using HttpClient admin = await AdminAsync();

        foreach (HttpClient reader in new[] { sara, nora, w.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "diagnosis.medical_diagnoses.supervisor_only",
                SaveFactsAsync(reader, w.Student, new { noorCategory = "أ" }, null));
        }

        foreach (HttpClient outsider in new[] { w.Omar, teacher, admin })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.students.not_found",
                SaveFactsAsync(outsider, w.Student, new { noorCategory = "أ" }, null));
        }

        Assert.Equal(JsonValueKind.Null, (await PageAsync(w.Huda, w.Student)).GetProperty("facts").GetProperty("version").ValueKind);
    }

    [Fact]
    public async Task WhenTheStudentMoves_TheNewBranchSeesEverything_AndTheOldOneNoMore()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.Autism });
        await SaveFactsAsync(w.Huda, w.Student, new { noorCategory = "توحد" }, null);
        using HttpClient sara = await SaraAsync();
        await PageAsync(sara, w.Student);

        await MoveToJeddahAsync(w.Ahmed, w.Student);

        JsonElement page = await PageAsync(w.Omar, w.Student);
        Assert.Equal(Id(record), Id(Assert.Single(Records(page))));
        Assert.Equal("توحد", Text(page.GetProperty("facts"), "noorCategory"));
        Assert.True(page.GetProperty("canEdit").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await MarkAsync(w.Omar, record)).StatusCode);
        foreach (HttpClient old in new[] { w.Huda, sara })
        {
            await AssertHiddenAsync(old, w.Student, record, w.Catalog.Autism);
        }
    }

    [Fact]
    public async Task EveryChange_IsAuditedWithWhoAndWhen_WithoutWhatTheStudentHas()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new
        {
            diagnosisId = w.Catalog.Autism, subtypeCode = "CLASSIC", severity = "Profound", reportCode = "F84-SECRET", bodyName = "BODY-SECRET",
            professionalName = "PERSON-SECRET", reportNumber = "NUMBER-SECRET", recommendations = "ADVICE-SECRET", notes = "NOTE-SECRET",
        });
        await MarkAsync(w.Layla, record);
        await SaveFactsAsync(w.Huda, w.Student, new { noorCategory = "NOOR-SECRET", disabilityCardNumber = "CARD-SECRET" }, null);
        uint version = Version((await PageAsync(w.Huda, w.Student)).GetProperty("facts"));
        await SaveFactsAsync(w.Layla, w.Student, new { noorCategory = "NOOR-SECRET", disabilityCardNumber = "OTHER-SECRET" }, version);

        string everything = string.Empty;
        foreach ((string entity, Guid id, string changed) in new[] { ("MedicalDiagnosis", Id(record), "State"), ("StudentFacts", w.Student, "DisabilityCardNumber") })
        {
            JsonElement[] entries = [.. (await SendAsync(w.Ahmed, HttpMethod.Get, $"/api/v1/audit?entity={entity}&entityId={id}", null, HttpStatusCode.OK))
                .GetProperty("items").EnumerateArray()];
            Assert.Equal(2, entries.Length);
            JsonElement created = entries.Single(e => Text(e, "action") == "Create");
            JsonElement updated = entries.Single(e => Text(e, "action") == "Update");
            Assert.Equal(("huda@masara.test", "layla@masara.test"), (Text(created, "userEmail"), Text(updated, "userEmail")));
            Assert.All(entries, e => Assert.InRange(
                e.GetProperty("timestamp").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5)));
            Assert.True(updated.GetProperty("newValues").TryGetProperty(changed, out _));
            Assert.False(updated.GetProperty("newValues").TryGetProperty(entity == "StudentFacts" ? "NoorCategory" : "Notes", out _));
            everything += string.Concat(entries.Select(e => e.GetRawText()));
        }

        Assert.All(
            new[] { "SECRET", "CLASSIC", "Profound", "ASD", "Autism", "DEV", "Developmental", w.Catalog.Autism.ToString(), w.Catalog.Developmental.ToString() },
            told => Assert.DoesNotContain(told, everything, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARecord_KeepsTheNamesItWasEnteredWith_AndItsDiagnosisAndCategoryAreInUse()
    {
        using DiagnosisWorld w = await WorldAsync();
        JsonElement record = await AddAsync(w.Huda, w.Student, new { diagnosisId = w.Catalog.HearingLoss, subtypeCode = "CONDUCTIVE" });
        await MarkAsync(w.Huda, record);
        string hearing = $"{Catalog}/medical-diagnoses/{w.Catalog.HearingLoss}";
        string sensory = $"{Catalog}/medical-categories/{w.Catalog.Sensory}";

        // The catalog renames the diagnosis, drops its sub-type and moves it to the other category.
        await SendAsync(w.Layla, HttpMethod.Put, hearing,
            new { code = "HEARING", nameAr = "اسم جديد", nameEn = "New name", parentId = w.Catalog.Developmental }, HttpStatusCode.OK);

        JsonElement kept = Assert.Single(Records(await PageAsync(w.Huda, w.Student)));
        Assert.Equal((w.Catalog.HearingLoss, "HEARING", "ضعف السمع", "Hearing loss"), Name(kept, "diagnosis"));
        Assert.Equal((w.Catalog.Sensory, "SENS", "الإعاقات الحسية", "Sensory impairments"), Name(kept, "category"));
        Assert.Equal("Conductive", Text(kept.GetProperty("subtype"), "nameEn"));

        // Nothing but the record uses either of them now.
        foreach (string entry in new[] { hearing, sensory })
        {
            JsonElement refused = await SendAsync(w.Layla, HttpMethod.Delete, entry, null, HttpStatusCode.Conflict);
            JsonElement usage = Assert.Single(refused.GetProperty("usage").EnumerateArray());
            Assert.Equal(("diagnosis.medical_diagnoses", 1), (Text(usage, "kind"), usage.GetProperty("count").GetInt32()));
        }

        await SendAsync(w.Layla, HttpMethod.Delete, $"{Catalog}/medical-diagnoses/{w.Catalog.Adhd}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ADiagnosisDeletedAtTheSameMoment_IsNoLongerOffered()
    {
        using DiagnosisWorld w = await WorldAsync();

        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            "delete from catalog.definitions where \"Id\" = @entry", [("entry", w.Catalog.Adhd)],
            () => SendVersionedAsync(w.Huda, HttpMethod.Post, RecordsOf(w.Student), new { diagnosisId = w.Catalog.Adhd }, null));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "diagnosis.medical_diagnoses.diagnosis_not_offered", Task.FromResult(refused));
        Assert.Empty(Records(await PageAsync(w.Huda, w.Student)));
    }

    private static Task<HttpResponseMessage> SaveFactsAsync(HttpClient client, Guid student, object facts, uint? version) =>
        SendVersionedAsync(client, HttpMethod.Put, $"{Diagnosis}/students/{student}/facts", facts, version);
    /// <summary>The page, a new record and the mark all answer 404.</summary>
    private static async Task AssertHiddenAsync(HttpClient client, Guid student, JsonElement? record, Guid diagnosisId)
    {
        const string noStudent = "diagnosis.students.not_found";
        await AssertRefusedAsync(HttpStatusCode.NotFound, noStudent, client.GetAsync(TestApi.Url(RecordsOf(student))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, noStudent, SendVersionedAsync(client, HttpMethod.Post, RecordsOf(student), new { diagnosisId }, null));
        if (record is { } known)
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "diagnosis.medical_diagnoses.not_found", MarkAsync(client, known));
        }
    }

    private static (Guid Id, string? Code, string? NameAr, string? NameEn) Name(JsonElement record, string property) =>
        record.GetProperty(property) is var name ? (Id(name), Text(name, "code"), Text(name, "nameAr"), Text(name, "nameEn")) : default;
}
