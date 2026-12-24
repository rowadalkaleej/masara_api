using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// The Ministry's 14 medical categories and the planned diagnoses (masara_docs issue 58), created with the starter seed
/// as unreviewed definitions. Names, reference codes and sub-types come from the retired Diagnosis module's seed; a
/// reference code it did not have is left empty. Only autism, ADHD, specific learning disability and intellectual
/// disability are active. The required specializations are a proposal for a specialist to confirm: a category lists only
/// what every diagnosis under it needs, and each diagnosis below names its full list. Seeded as its own are only those its
/// category does not have: it inherits the rest, so one removed from the category is gone from the diagnosis too.
/// </summary>
internal static class MedicalCatalogSeed
{
    public static IReadOnlyList<SeedDefinition> Items { get; } = Build();

    private static IReadOnlyList<SeedDefinition> Build()
    {
        SeedDefinition[] categories = [.. Categories()];
        return [.. categories, .. Diagnoses().Select(d => d with { Links = Requires([.. Required(d).Except(Required(categories.Single(c => c.Code == d.Parent)))]) })];
    }

    private static IEnumerable<SeedDefinition> Categories() =>
    [
        Category("ID", "الإعاقة الفكرية", "Intellectual disabilities", "SET", "IDS", "PSY", "SLP", "OT", "BEH"),
        Category("LD", "صعوبات التعلم", "Learning disabilities", "SET", "LDS", "PSY"),
        Category("ASD", "اضطراب طيف التوحد", "Autism spectrum disorder", "SET", "AUT", "PSY", "SLP", "OT", "BEH"),
        Category("ADHD", "اضطراب فرط الحركة وتشتت الانتباه", "ADHD", "SET", "PSY", "BEH"),
        Category("NDD", "اضطرابات النمو العصبي الأخرى", "Other neurodevelopmental disorders", "SET", "PSY"),
        Category("COMM", "اضطرابات التواصل (النطق واللغة)", "Communication disorders", "SLP"),
        Category("HI", "الإعاقة السمعية", "Hearing impairments", "SET", "SLP"),
        Category("VI", "الإعاقة البصرية", "Visual impairments", "SET", "OT"),
        Category("DB", "الصمم وكف البصر", "Deafblindness", "SET", "SLP", "OT"),
        Category("PD", "الإعاقة الجسمية والحركية", "Physical disabilities", "PT", "OT"),
        Category("GEN", "المتلازمات الوراثية", "Genetic syndromes", "SET", "PSY", "SLP"),
        Category("EBD", "الاضطرابات السلوكية والانفعالية", "Emotional and behavioural disorders", "PSY", "BEH"),
        Category("HLTH", "الحالات الصحية المزمنة", "Chronic health conditions", "SET", "SW"),
        Category("MD", "الإعاقات المتعددة", "Multiple disabilities", "SET", "PSY", "SLP", "OT", "PT"),
    ];

    private static IEnumerable<SeedDefinition> Diagnoses() =>
    [
        Diagnosis("ID", "ID", "الإعاقة الفكرية", "Intellectual disability", ["SET", "IDS", "PSY", "SLP", "OT", "BEH"],
            "F70, F71, F72, F73, F79", "6A00.0, 6A00.1, 6A00.2, 6A00.3, 6A00.4", "F70, F71, F72, F73", severity: true, active: true),
        Diagnosis("GDD", "NDD", "تأخر النمو الشامل", "Global developmental delay", ["SET", "PSY", "SLP", "OT", "PT", "EIS"], "F88", "6A00.4", "F88"),
        // The old seed's only code for this one was of ICD-10-CM, which is none of the three systems.
        Diagnosis("SLOW", "NDD", "بطء التعلم", "Slow learner (borderline intellectual functioning)", ["SET", "PSY", "LDS"]),
        Diagnosis("ASD", "ASD", "اضطراب طيف التوحد", "Autism spectrum disorder", ["SET", "AUT", "PSY", "SLP", "OT", "BEH"],
            "F84.0, F84.1, F84.5, F84.9", "6A02.0, 6A02.1, 6A02.2, 6A02.3, 6A02.5, 6A02.Z", "F84.0", severity: true, active: true, subtypes:
            [
                ("WITH_ID", "مع إعاقة فكرية", "With intellectual impairment"), ("WITHOUT_ID", "دون إعاقة فكرية", "Without intellectual impairment"),
                ("WITH_LANG", "مع اضطراب لغوي", "With language impairment"), ("WITHOUT_LANG", "دون اضطراب لغوي", "Without language impairment"),
                ("CATATONIA", "مع الجمود الحركي", "With catatonia"),
            ]),
        Diagnosis("ADHD", "ADHD", "اضطراب فرط الحركة وتشتت الانتباه", "Attention deficit hyperactivity disorder", ["SET", "PSY", "BEH"],
            "F90.0, F90.1, F90.9", "6A05.0, 6A05.1, 6A05.2", "F90.0, F90.1, F90.2, F90.8, F90.9", severity: true, active: true, subtypes:
            [
                ("INATTENTIVE", "نمط تشتت الانتباه الغالب", "Predominantly inattentive"),
                ("HYPERACTIVE", "نمط فرط الحركة والاندفاع الغالب", "Predominantly hyperactive-impulsive"),
                ("COMBINED", "النمط المختلط", "Combined"), ("REMISSION", "في حالة هدوء جزئي", "In partial remission"),
            ]),
        Diagnosis("SLD", "LD", "صعوبات التعلم المحددة", "Specific learning disability", ["SET", "LDS", "PSY"],
            "F81.0, F81.1, F81.2, F81.3", "6A03.0, 6A03.1, 6A03.2, 6A03.3", "F81.0, F81.81, F81.2", severity: true, active: true, subtypes:
            [
                ("READING", "عسر القراءة", "Reading (dyslexia)"), ("WRITING", "عسر الكتابة", "Written expression (dysgraphia)"),
                ("MATH", "عسر الحساب", "Mathematics (dyscalculia)"),
                ("R_ACCURACY", "دقة قراءة الكلمات", "Word reading accuracy"), ("R_FLUENCY", "طلاقة القراءة", "Reading rate or fluency"),
                ("R_COMPREHENSION", "فهم المقروء", "Reading comprehension"),
                ("W_SPELLING", "الإملاء", "Spelling"), ("W_GRAMMAR", "القواعد وعلامات الترقيم", "Grammar and punctuation"),
                ("W_ORGANISATION", "وضوح الكتابة وتنظيمها", "Clarity and organisation"),
                ("M_NUMBER", "الحس العددي", "Number sense"), ("M_FACTS", "حفظ الحقائق الحسابية", "Memory of arithmetic facts"),
                ("M_CALC", "دقة الحساب وطلاقته", "Accurate or fluent calculation"), ("M_REASONING", "الاستدلال الرياضي", "Mathematical reasoning"),
            ]),
        Diagnosis("LANG", "COMM", "اضطراب اللغة", "Language disorder", ["SLP", "SET"], "F80.1, F80.2", "6A01.20, 6A01.21, 6A01.23", "F80.2", severity: true, subtypes:
            [("RECEPTIVE", "استقبالي", "Receptive"), ("EXPRESSIVE", "تعبيري", "Expressive"), ("MIXED", "استقبالي وتعبيري", "Both")]),
        Diagnosis("SSD", "COMM", "اضطراب أصوات الكلام (النطق)", "Speech sound disorder", ["SLP"], "F80.0", "6A01.0", "F80.0", severity: true, subtypes:
            [("ARTICULATION", "نطقي", "Articulation"), ("PHONOLOGICAL", "فونولوجي", "Phonological")]),
        Diagnosis("STUT", "COMM", "التأتأة (اضطراب الطلاقة)", "Childhood-onset fluency disorder (stuttering)", ["SLP", "PSY"], "F98.5", "6A01.1", "F80.81", severity: true),
        Diagnosis("SPCD", "COMM", "اضطراب التواصل الاجتماعي (البراغماتي)", "Social (pragmatic) communication disorder", ["SLP", "PSY"], null, "6A01.22", "F80.82"),
        Diagnosis("CAS", "COMM", "أبراكسيا الكلام", "Childhood apraxia of speech", ["SLP", "OT"], "R48.2", severity: true),
        Diagnosis("VOICE", "COMM", "اضطراب الصوت", "Voice disorder", ["SLP"], "R49"),
        Diagnosis("HI", "HI", "الإعاقة السمعية (الصمم وضعف السمع)", "Hearing impairment", ["SET", "SLP"], "H90.3, H90.0, H90.6, H91.9", "AB50, AB51, AB52", severity: true, subtypes:
            [("DEAF", "أصم", "Deaf"), ("HOH", "ضعيف سمع", "Hard of hearing")]),
        Diagnosis("VI", "VI", "الإعاقة البصرية (كف البصر وضعف البصر)", "Visual impairment", ["SET", "OT"], "H54.0, H54.1, H54.2", "9D90", severity: true, subtypes:
            [("BLIND", "كفيف", "Blind"), ("LOW_VISION", "ضعيف بصر", "Low vision"), ("CVI", "ضعف بصري دماغي", "Cortical visual impairment")]),
        Diagnosis("DB", "DB", "الصمم وكف البصر", "Deafblindness", ["SET", "SLP", "OT"], severity: true),
        Diagnosis("CP", "PD", "الشلل الدماغي", "Cerebral palsy", ["PT", "OT", "SLP", "SET"],
            "G80.0, G80.1, G80.2, G80.3, G80.4, G80.8", "8D20, 8D21, 8D22", severity: true, subtypes:
            [
                ("SPASTIC", "تشنجي", "Spastic"), ("DYSKINETIC", "خللي الحركة", "Dyskinetic"), ("ATAXIC", "ترنحي", "Ataxic"), ("MIXED", "مختلط", "Mixed"),
                ("HEMI_R", "شلل نصفي أيمن", "Hemiplegia, right"), ("HEMI_L", "شلل نصفي أيسر", "Hemiplegia, left"),
                ("DIPLEGIA", "شلل سفلي", "Diplegia"), ("QUADRIPLEGIA", "شلل رباعي", "Quadriplegia"),
            ]),
        Diagnosis("MDYS", "PD", "الضمور العضلي", "Muscular dystrophy", ["PT", "OT", "PSY"], "G71.0", "8C70", subtypes:
            [("DUCHENNE", "دوشين", "Duchenne"), ("BECKER", "بيكر", "Becker"), ("OTHER", "أخرى", "Other")]),
        Diagnosis("SPB", "PD", "الصلب المشقوق", "Spina bifida", ["PT", "OT"], "Q05", "LA02"),
        Diagnosis("DCD", "PD", "اضطراب النمو التناسقي", "Developmental coordination disorder", ["PT", "OT"], "F82", "6A04", "F82", severity: true, subtypes:
            [("FINE", "حركي دقيق", "Fine motor"), ("GROSS", "حركي كبير", "Gross motor")]),
        Diagnosis("LIMB", "PD", "فقد أو بتر طرف", "Limb difference or amputation", ["PT", "OT"], "Z89, Q71"),
        Diagnosis("DOWN", "GEN", "متلازمة داون", "Down syndrome", ["SET", "IDS", "PSY", "SLP", "OT", "PT"], "Q90.0, Q90.1, Q90.2, Q90.9", "LD40.0", subtypes:
            [("TRISOMY", "التثلث الصبغي ٢١", "Trisomy 21"), ("TRANSLOCATION", "الانتقال الصبغي", "Translocation"), ("MOSAIC", "الفسيفسائي", "Mosaic")]),
        Diagnosis("FRAX", "GEN", "متلازمة الصبغي X الهش", "Fragile X syndrome", ["SET", "IDS", "PSY", "SLP", "OT", "BEH"], "Q99.2", "LD55", subtypes:
            [("FULL", "طفرة كاملة", "Full mutation"), ("PRE", "طفرة أولية", "Premutation")]),
        Diagnosis("PWS", "GEN", "متلازمة برادر ويلي", "Prader-Willi syndrome", ["SET", "IDS", "PSY", "SLP", "PT", "BEH"], "Q87.1"),
        Diagnosis("GENO", "GEN", "متلازمة وراثية أخرى", "Other genetic syndrome", ["SET", "PSY", "SLP"]),
        Diagnosis("ODD", "EBD", "اضطراب التحدي المعارض", "Oppositional defiant disorder", ["PSY", "BEH", "SW"], "F91.3", "6C90", "F91.3", severity: true),
        Diagnosis("CD", "EBD", "اضطراب المسلك", "Conduct disorder", ["PSY", "BEH", "SW"], "F91", "6C91", severity: true),
        Diagnosis("ANX", "EBD", "اضطرابات القلق", "Anxiety disorders", ["PSY", "BEH"], "F93.0, F41", "6B05, 6B00", "F93.0, F41.1"),
        Diagnosis("SMUT", "EBD", "الصمت الانتقائي", "Selective mutism", ["PSY", "BEH", "SLP"], "F94.0", "6B06", "F94.0"),
        Diagnosis("OCD", "EBD", "اضطراب الوسواس القهري", "Obsessive-compulsive disorder", ["PSY", "BEH"], "F42", "6B20", "F42.2"),
        Diagnosis("TIC", "EBD", "اضطراب العرّات ومتلازمة توريت", "Tic disorders and Tourette syndrome", ["PSY", "BEH"], "F95.2", "8A05.00", "F95.2", subtypes:
            [("MOTOR", "حركية", "Motor"), ("VOCAL", "صوتية", "Vocal")]),
        Diagnosis("DEP", "EBD", "اضطرابات الاكتئاب", "Depressive disorders", ["PSY", "BEH", "SW"], "F32", "6A70", severity: true),
        Diagnosis("EPI", "HLTH", "الصرع", "Epilepsy", ["SET", "SW", "PSY"], "G40", "8A60"),
        Diagnosis("CHRON", "HLTH", "حالة صحية مزمنة أخرى", "Other chronic condition", ["SET", "SW"]),
        Diagnosis("MULTI", "MD", "الإعاقات المتعددة", "Multiple disabilities", ["SET", "PSY", "SLP", "OT", "PT"]),
    ];

    private static SeedDefinition Category(string code, string ar, string en, params string[] specializations) =>
        new(C.MedicalCategory, code, ar, en) { Links = Requires(specializations) };

    /// <param name="severity">Whether the old seed had a severity scale for it; the scales themselves are gone.</param>
    private static SeedDefinition Diagnosis(
        string code, string category, string ar, string en, string[] specializations, string? icd10 = null, string? icd11 = null, string? dsm5Tr = null,
        bool severity = false, bool active = false, (string Code, string Ar, string En)[]? subtypes = null)
    {
        JsonObject attributes = [];
        foreach ((string name, string? codes) in new[] { ("icd10", icd10), ("icd11", icd11), ("dsm5Tr", dsm5Tr) })
        {
            if (codes is not null)
            {
                attributes[name] = codes;
            }
        }

        if (subtypes is not null)
        {
            attributes["subtypes"] = new JsonArray(
                [.. subtypes.Select(s => (JsonNode)new JsonObject { ["code"] = s.Code, ["nameAr"] = s.Ar, ["nameEn"] = s.En })]);
        }

        attributes["usesSeverity"] = severity;
        return new(C.MedicalDiagnosis, code, ar, en)
        {
            Parent = category, ParentType = C.MedicalCategory, IsActive = active, Attributes = attributes, Links = Requires(specializations),
        };
    }

    private const string RequiredSpecializations = "requiredSpecializations";

    private static Dictionary<string, IReadOnlyList<string>> Requires(string[] specializations) => new() { [RequiredSpecializations] = specializations };

    private static IReadOnlyList<string> Required(SeedDefinition medical) => medical.Links![RequiredSpecializations];
}
