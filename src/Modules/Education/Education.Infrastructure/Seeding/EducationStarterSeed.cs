using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using E = Education.Contracts.EducationDefinitions;

namespace Education.Infrastructure.Seeding;

/// <summary>
/// The BRD's stages, Saudi grades, subjects, programs, facility types and group types
/// (plans/educational-foundation/seed-data.md), created once as unreviewed definitions when
/// <c>Seed:EducationStarter</c> is true (decision D9).
/// </summary>
internal static class EducationStarterSeed
{
    public static IReadOnlyList<SeedDefinition> Items { get; } = Build();

    private static List<SeedDefinition> Build()
    {
        List<SeedDefinition> items = [];

        foreach ((string code, string ar, string en, int min, int? max) in new (string, string, string, int, int?)[]
        {
            ("EI", "التدخل المبكر", "Early Intervention", 0, 36),
            ("KG", "رياض الأطفال", "Kindergarten", 36, 72),
            ("PRI", "المرحلة الابتدائية", "Primary Education", 72, 144),
            ("INT", "المرحلة المتوسطة", "Intermediate Education", 144, 180),
            ("SEC", "المرحلة الثانوية", "Secondary Education", 180, 216),
            ("TRN", "المرحلة الانتقالية", "Transition Education", 192, 252),
            ("VOC", "التأهيل المهني", "Vocational Preparation", 192, null),
        })
        {
            JsonObject attributes = new() { ["ageMinMonths"] = min };
            if (max is { } m)
            {
                attributes["ageMaxMonths"] = m;
            }

            items.Add(new(E.Stage, code, ar, en) { Attributes = attributes });
        }

        // Saudi grades; EI, TRN and VOC have none (AC-002).
        string[] kgAr = ["المستوى الأول", "المستوى الثاني", "المستوى الثالث"];
        for (int i = 0; i < 3; i++)
        {
            items.Add(new(E.Grade, $"KG{i + 1}", kgAr[i], $"KG {i + 1}") { Parent = "KG", ParentType = E.Stage });
        }

        string[] ordinals = ["الأول", "الثاني", "الثالث", "الرابع", "الخامس", "السادس"];
        string[] ordinalsEn = ["First", "Second", "Third", "Fourth", "Fifth", "Sixth"];
        for (int i = 0; i < 6; i++)
        {
            items.Add(new(E.Grade, $"G{i + 1}", $"الصف {ordinals[i]} الابتدائي", $"Grade {i + 1}") { Parent = "PRI", ParentType = E.Stage });
        }

        for (int i = 0; i < 3; i++)
        {
            items.Add(new(E.Grade, $"G{i + 7}", $"الصف {ordinals[i]} المتوسط", $"Grade {i + 7} ({ordinalsEn[i]} Intermediate)")
            {
                Parent = "INT", ParentType = E.Stage,
            });
        }

        for (int i = 0; i < 3; i++)
        {
            items.Add(new(E.Grade, $"G{i + 10}", $"الصف {ordinals[i]} الثانوي", $"Grade {i + 10} ({ordinalsEn[i]} Secondary)")
            {
                Parent = "SEC", ParentType = E.Stage,
            });
        }

        foreach ((string code, string ar, string en) in new[]
        {
            ("ARB", "اللغة العربية", "Arabic Language"),
            ("ENG", "اللغة الإنجليزية", "English Language"),
            ("MTH", "الرياضيات", "Mathematics"),
            ("SCI", "العلوم", "Science"),
            ("ISL", "الدراسات الإسلامية", "Islamic Studies"),
            ("CMP", "مهارات الحاسب", "Computer Skills"),
            ("FMT", "الرياضيات الوظيفية", "Functional Mathematics"),
            ("FLT", "القراءة والكتابة الوظيفية", "Functional Literacy"),
            ("LFS", "المهارات الحياتية", "Life Skills"),
        })
        {
            items.Add(new(E.Subject, code, ar, en));
        }

        foreach ((string code, string ar, string en, string[] stages) in new (string, string, string, string[])[]
        {
            ("P-EI", "التدخل المبكر", "Early Intervention", ["EI"]),
            ("P-AUT", "دعم اضطراب طيف التوحد", "Autism Support", []),
            ("P-ID", "دعم ذوي الإعاقة الذهنية", "Intellectual Disability Support", []),
            ("P-LD", "دعم ذوي صعوبات التعلم", "Learning Disabilities Support", []),
            ("P-MD", "دعم ذوي الإعاقات المتعددة", "Multiple Disabilities Support", []),
            ("P-ACD", "التنمية الأكاديمية", "Academic Development", []),
            ("P-IL", "الحياة المستقلة", "Independent Living", []),
            ("P-SOC", "تنمية المهارات الاجتماعية", "Social Skills Development", []),
            ("P-COM", "تنمية التواصل", "Communication Development", []),
            ("P-VOC", "التأهيل المهني", "Vocational Preparation", ["VOC"]),
            ("P-TRN", "برنامج الانتقال", "Transition Program", ["TRN"]),
        })
        {
            items.Add(new(E.Program, code, ar, en)
            {
                Links = stages.Length == 0 ? null : new Dictionary<string, IReadOnlyList<string>> { ["stages"] = stages },
            });
        }

        foreach ((string code, string ar, string en) in new[]
        {
            ("CLS", "فصل دراسي", "Classroom"),
            ("SLT", "غرفة علاج النطق والتخاطب", "Speech Therapy Room"),
            ("OT", "غرفة العلاج الوظيفي", "Occupational Therapy Room"),
            ("SNS", "الغرفة الحسية", "Sensory Room"),
            ("RES", "غرفة المصادر", "Resource Room"),
            ("ASM", "غرفة التقييم", "Assessment Room"),
            ("LFS", "غرفة المهارات الحياتية", "Life Skills Room"),
            ("VOC", "الورشة المهنية", "Vocational Workshop"),
            ("PT", "غرفة العلاج الطبيعي", "Physical Therapy Room"),
        })
        {
            items.Add(new(E.FacilityType, code, ar, en));
        }

        foreach ((string code, string ar, string en) in new[]
        {
            ("PRIMARY", "المجموعة التعليمية الأساسية", "Primary Educational Group"),
            ("ACAD", "مجموعة أكاديمية", "Academic Group"),
            ("DEV", "مجموعة نمائية", "Developmental Group"),
            ("THER", "مجموعة علاجية", "Therapy Group"),
            ("SOC", "مجموعة المهارات الاجتماعية", "Social Skills Group"),
            ("LIFE", "مجموعة المهارات الحياتية", "Life Skills Group"),
            ("VOC", "مجموعة مهنية", "Vocational Group"),
        })
        {
            items.Add(new(E.GroupType, code, ar, en) { Attributes = new JsonObject { ["isPrimary"] = code == "PRIMARY" } });
        }

        return items;
    }
}
