using BuildingBlocks.Definitions;
using Education.Domain.Structure;
using Education.Infrastructure.Persistence;
using Education.Infrastructure.Structure;
using Microsoft.EntityFrameworkCore;
using E = Education.Contracts.EducationDefinitions;

namespace Education.Infrastructure.Seeding;

/// <summary>
/// Writes the starter stages, grades, subjects, specializations and programs once, in order (decision D9): an existing code is left as
/// the administrators keep it, and a code seeded before (<c>education.seed_markers</c>) is never created again.
/// </summary>
internal static class EducationSeeder
{
    public static async Task<int> SeedAsync(EducationDbContext db, IEnumerable<SeedDefinition> items, DateTimeOffset now, CancellationToken ct)
    {
        HashSet<(string, string)> seeded = [.. (await db.SeedMarkers.AsNoTracking().ToListAsync(ct)).Select(m => (m.Type, m.Code))];
        List<EducationDefinition> existing = await db.Structure.AsNoTracking().ToListAsync(ct);
        Dictionary<(string, string), Guid> ids = existing.ToDictionary(d => (StructureService.TypeOf(d), d.Code), d => d.Id);
        var sequences = existing.GroupBy(d => (StructureService.TypeOf(d), StructureService.ParentOf(d)))
            .ToDictionary(g => g.Key, g => g.Max(d => d.Sequence));
        int created = 0;

        foreach (SeedDefinition item in items)
        {
            if (seeded.Contains((item.Type, item.Code)) || ids.ContainsKey((item.Type, item.Code)))
            {
                continue;
            }

            Guid? parentId = item.Parent is { } p && ids.TryGetValue((item.ParentType ?? item.Type, p), out Guid pid) ? pid : null;
            if (item.Parent is not null && parentId is null)
            {
                continue;
            }

            int sequence = sequences.GetValueOrDefault((item.Type, parentId)) + 1;
            sequences[(item.Type, parentId)] = sequence;
            var id = Guid.CreateVersion7();
            EducationDefinition definition = item.Type switch
            {
                E.Stage => Stage.Create(id, item.Code, sequence, now, null),
                E.Grade => Grade.Create(id, parentId!.Value, item.Code, sequence, now, null),
                E.Subject => Subject.Create(id, item.Code, sequence, now, null),
                E.Specialization => Specialization.Create(id, item.Code, sequence, now, null),
                E.Program => Program.Create(id, item.Code, sequence, now, null),
                _ => throw new InvalidOperationException($"Unknown Education definition type {item.Type}."),
            };
            definition.SetNames(item.NameAr, item.NameEn, item.DescriptionAr, item.DescriptionEn);
            StructureService.ApplyAttributes(definition, item.Attributes ?? []);
            db.Add(definition);

            if (definition is Program program && item.Links is { } links)
            {
                Dictionary<string, IReadOnlyList<Guid>> sets = new(StringComparer.Ordinal);
                foreach ((string name, IReadOnlyList<string> codes) in links)
                {
                    string target = E.Registry.Get(E.Program).Link(name)!.TargetType;
                    Guid[] targetIds = [.. codes.Select(c => ids.TryGetValue((target, c), out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Order()];
                    sets[name] = targetIds;
                    foreach (Guid t in targetIds)
                    {
                        db.Add<object>(name switch
                        {
                            "stages" => new ProgramStage { ProgramId = id, StageId = t },
                            "grades" => new ProgramGrade { ProgramId = id, GradeId = t },
                            "subjects" => new ProgramSubject { ProgramId = id, SubjectId = t },
                            "diagnosisCategories" => new ProgramDiagnosisCategory { ProgramId = id, DiagnosisCategoryId = t },
                            _ => new ProgramSpecialization { ProgramId = id, SpecializationId = t },
                        });
                    }
                }

                program.SetLinks(StructureService.Mirror(sets));
            }

            db.SeedMarkers.Add(DefinitionSeedMarker.Create(item.Type, item.Code, now));
            ids[(item.Type, item.Code)] = id;
            created++;
        }

        await db.SaveChangesAsync(ct);
        return created;
    }
}
