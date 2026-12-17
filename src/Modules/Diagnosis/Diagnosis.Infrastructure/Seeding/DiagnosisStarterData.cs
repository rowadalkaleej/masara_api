using Diagnosis.Domain.Definitions;

namespace Diagnosis.Infrastructure.Seeding;

/// <summary>
/// The starter list of Diagnosis v2 step 1 (database.md §4, D6): the 14 categories and 34 diagnoses of
/// plans/diagnosis/diagnoses.md with their ICD-10, ICD-11 and DSM-5-TR codes as classifications. Everything is seeded
/// as Draft (D5) for a specialist to check and activate; giftedness is not seeded (DX13). The official name of a
/// classification is the diagnosis's English name (with the code's own label, when it has one) until a specialist
/// edits it.
/// </summary>
internal static class DiagnosisStarterData
{
    internal sealed record Category(string Code, string Ar, string En);

    internal sealed record Code(string System, string StandardCode, string? SystemOther, string? LabelEn);

    internal sealed record Dx(string Code, string Category, string Ar, string En, DiagnosisNature Nature, Code[] Codes);

    public static readonly Category[] Categories =
    [
        new("ID", "الإعاقة الفكرية", "Intellectual disabilities"),
        new("LD", "صعوبات التعلم", "Learning disabilities"),
        new("ASD", "اضطراب طيف التوحد", "Autism spectrum disorder"),
        new("ADHD", "اضطراب فرط الحركة وتشتت الانتباه", "ADHD"),
        new("NDD", "اضطرابات النمو العصبي الأخرى", "Other neurodevelopmental disorders"),
        new("COMM", "اضطرابات التواصل (النطق واللغة)", "Communication disorders"),
        new("HI", "الإعاقة السمعية", "Hearing impairments"),
        new("VI", "الإعاقة البصرية", "Visual impairments"),
        new("DB", "الصمم وكف البصر", "Deafblindness"),
        new("PD", "الإعاقة الجسمية والحركية", "Physical disabilities"),
        new("GEN", "المتلازمات الوراثية", "Genetic syndromes"),
        new("EBD", "الاضطرابات السلوكية والانفعالية", "Emotional and behavioural disorders"),
        new("HLTH", "الحالات الصحية المزمنة", "Chronic health conditions"),
        new("MD", "الإعاقات المتعددة", "Multiple disabilities"),
    ];

    public static readonly Dx[] Diagnoses =
    [
        new("ID", "ID", "الإعاقة الفكرية", "Intellectual disability", DiagnosisNature.Clinical, [C("ICD10", "F70", null, "Mild"), C("ICD10", "F71", null, "Moderate"), C("ICD10", "F72", null, "Severe"), C("ICD10", "F73", null, "Profound"), C("ICD10", "F79", null, null), C("ICD11", "6A00.0", null, "Mild"), C("ICD11", "6A00.1", null, "Moderate"), C("ICD11", "6A00.2", null, "Severe"), C("ICD11", "6A00.3", null, "Profound"), C("ICD11", "6A00.4", null, "Provisional"), C("DSM5TR", "F70", null, null), C("DSM5TR", "F71", null, null), C("DSM5TR", "F72", null, null), C("DSM5TR", "F73", null, null)]),
        new("GDD", "NDD", "تأخر النمو الشامل", "Global developmental delay", DiagnosisNature.Clinical, [C("ICD10", "F88", null, null), C("ICD11", "6A00.4", null, null), C("DSM5TR", "F88", null, null)]),
        new("SLOW", "NDD", "بطء التعلم", "Slow learner (borderline intellectual functioning)", DiagnosisNature.SchoolConcern, [C("Other", "R41.83", "ICD-10-CM", null)]),
        new("ASD", "ASD", "اضطراب طيف التوحد", "Autism spectrum disorder", DiagnosisNature.Clinical, [C("ICD10", "F84.0", null, "Childhood autism"), C("ICD10", "F84.1", null, "Atypical autism"), C("ICD10", "F84.5", null, "Asperger syndrome"), C("ICD10", "F84.9", null, null), C("ICD11", "6A02.0", null, null), C("ICD11", "6A02.1", null, null), C("ICD11", "6A02.2", null, null), C("ICD11", "6A02.3", null, null), C("ICD11", "6A02.5", null, null), C("ICD11", "6A02.Z", null, null), C("DSM5TR", "F84.0", null, null)]),
        new("ADHD", "ADHD", "اضطراب فرط الحركة وتشتت الانتباه", "Attention deficit hyperactivity disorder", DiagnosisNature.Clinical, [C("ICD10", "F90.0", null, null), C("ICD10", "F90.1", null, null), C("ICD10", "F90.9", null, null), C("ICD11", "6A05.0", null, "Predominantly inattentive"), C("ICD11", "6A05.1", null, "Predominantly hyperactive-impulsive"), C("ICD11", "6A05.2", null, "Combined"), C("DSM5TR", "F90.0", null, null), C("DSM5TR", "F90.1", null, null), C("DSM5TR", "F90.2", null, null), C("DSM5TR", "F90.8", null, null), C("DSM5TR", "F90.9", null, null)]),
        new("SLD", "LD", "صعوبات التعلم المحددة", "Specific learning disability", DiagnosisNature.Clinical, [C("ICD10", "F81.0", null, "Reading"), C("ICD10", "F81.1", null, "Spelling"), C("ICD10", "F81.2", null, "Arithmetic"), C("ICD10", "F81.3", null, "Mixed"), C("ICD11", "6A03.0", null, null), C("ICD11", "6A03.1", null, null), C("ICD11", "6A03.2", null, null), C("ICD11", "6A03.3", null, null), C("DSM5TR", "F81.0", null, null), C("DSM5TR", "F81.81", null, null), C("DSM5TR", "F81.2", null, null)]),
        new("LANG", "COMM", "اضطراب اللغة", "Language disorder", DiagnosisNature.Clinical, [C("ICD10", "F80.1", null, "Expressive"), C("ICD10", "F80.2", null, "Receptive"), C("ICD11", "6A01.20", null, null), C("ICD11", "6A01.21", null, null), C("ICD11", "6A01.23", null, null), C("DSM5TR", "F80.2", null, null)]),
        new("SSD", "COMM", "اضطراب أصوات الكلام (النطق)", "Speech sound disorder", DiagnosisNature.Clinical, [C("ICD10", "F80.0", null, null), C("ICD11", "6A01.0", null, null), C("DSM5TR", "F80.0", null, null)]),
        new("STUT", "COMM", "التأتأة (اضطراب الطلاقة)", "Childhood-onset fluency disorder (stuttering)", DiagnosisNature.Clinical, [C("ICD10", "F98.5", null, null), C("ICD11", "6A01.1", null, null), C("DSM5TR", "F80.81", null, null)]),
        new("SPCD", "COMM", "اضطراب التواصل الاجتماعي (البراغماتي)", "Social (pragmatic) communication disorder", DiagnosisNature.Clinical, [C("ICD11", "6A01.22", null, null), C("DSM5TR", "F80.82", null, null)]),
        new("CAS", "COMM", "أبراكسيا الكلام", "Childhood apraxia of speech", DiagnosisNature.Clinical, [C("ICD10", "R48.2", null, null)]),
        new("VOICE", "COMM", "اضطراب الصوت", "Voice disorder", DiagnosisNature.Clinical, [C("ICD10", "R49", null, null)]),
        new("HI", "HI", "الإعاقة السمعية (الصمم وضعف السمع)", "Hearing impairment", DiagnosisNature.Clinical, [C("ICD10", "H90.3", null, "Sensorineural, bilateral"), C("ICD10", "H90.0", null, "Conductive, bilateral"), C("ICD10", "H90.6", null, "Mixed, bilateral"), C("ICD10", "H91.9", null, null), C("ICD11", "AB50", null, null), C("ICD11", "AB51", null, null), C("ICD11", "AB52", null, null)]),
        new("VI", "VI", "الإعاقة البصرية (كف البصر وضعف البصر)", "Visual impairment", DiagnosisNature.Clinical, [C("ICD10", "H54.0", null, null), C("ICD10", "H54.1", null, null), C("ICD10", "H54.2", null, null), C("ICD11", "9D90", null, null)]),
        new("DB", "DB", "الصمم وكف البصر", "Deafblindness", DiagnosisNature.Clinical, []),
        new("CP", "PD", "الشلل الدماغي", "Cerebral palsy", DiagnosisNature.Clinical, [C("ICD10", "G80.0", null, null), C("ICD10", "G80.1", null, null), C("ICD10", "G80.2", null, null), C("ICD10", "G80.3", null, null), C("ICD10", "G80.4", null, null), C("ICD10", "G80.8", null, null), C("ICD11", "8D20", null, null), C("ICD11", "8D21", null, null), C("ICD11", "8D22", null, null)]),
        new("MDYS", "PD", "الضمور العضلي", "Muscular dystrophy", DiagnosisNature.Clinical, [C("ICD10", "G71.0", null, null), C("ICD11", "8C70", null, null)]),
        new("SPB", "PD", "الصلب المشقوق", "Spina bifida", DiagnosisNature.Clinical, [C("ICD10", "Q05", null, null), C("ICD11", "LA02", null, null)]),
        new("DCD", "PD", "اضطراب النمو التناسقي", "Developmental coordination disorder", DiagnosisNature.Clinical, [C("ICD10", "F82", null, null), C("ICD11", "6A04", null, null), C("DSM5TR", "F82", null, null)]),
        new("LIMB", "PD", "فقد أو بتر طرف", "Limb difference or amputation", DiagnosisNature.Clinical, [C("ICD10", "Z89", null, null), C("ICD10", "Q71", null, null)]),
        new("DOWN", "GEN", "متلازمة داون", "Down syndrome", DiagnosisNature.Clinical, [C("ICD10", "Q90.0", null, null), C("ICD10", "Q90.1", null, null), C("ICD10", "Q90.2", null, null), C("ICD10", "Q90.9", null, null), C("ICD11", "LD40.0", null, null)]),
        new("FRAX", "GEN", "متلازمة الصبغي X الهش", "Fragile X syndrome", DiagnosisNature.Clinical, [C("ICD10", "Q99.2", null, null), C("ICD11", "LD55", null, null)]),
        new("PWS", "GEN", "متلازمة برادر ويلي", "Prader-Willi syndrome", DiagnosisNature.Clinical, [C("ICD10", "Q87.1", null, null)]),
        new("GENO", "GEN", "متلازمة وراثية أخرى", "Other genetic syndrome", DiagnosisNature.Clinical, []),
        new("ODD", "EBD", "اضطراب التحدي المعارض", "Oppositional defiant disorder", DiagnosisNature.Clinical, [C("ICD10", "F91.3", null, null), C("ICD11", "6C90", null, null), C("DSM5TR", "F91.3", null, null)]),
        new("CD", "EBD", "اضطراب المسلك", "Conduct disorder", DiagnosisNature.Clinical, [C("ICD10", "F91", null, null), C("ICD11", "6C91", null, null)]),
        new("ANX", "EBD", "اضطرابات القلق", "Anxiety disorders", DiagnosisNature.Clinical, [C("ICD10", "F93.0", null, "Separation anxiety"), C("ICD10", "F41", null, null), C("ICD11", "6B05", null, null), C("ICD11", "6B00", null, null), C("DSM5TR", "F93.0", null, null), C("DSM5TR", "F41.1", null, null)]),
        new("SMUT", "EBD", "الصمت الانتقائي", "Selective mutism", DiagnosisNature.Clinical, [C("ICD10", "F94.0", null, null), C("ICD11", "6B06", null, null), C("DSM5TR", "F94.0", null, null)]),
        new("OCD", "EBD", "اضطراب الوسواس القهري", "Obsessive-compulsive disorder", DiagnosisNature.Clinical, [C("ICD10", "F42", null, null), C("ICD11", "6B20", null, null), C("DSM5TR", "F42.2", null, null)]),
        new("TIC", "EBD", "اضطراب العرّات ومتلازمة توريت", "Tic disorders and Tourette syndrome", DiagnosisNature.Clinical, [C("ICD10", "F95.2", null, null), C("ICD11", "8A05.00", null, null), C("DSM5TR", "F95.2", null, null)]),
        new("DEP", "EBD", "اضطرابات الاكتئاب", "Depressive disorders", DiagnosisNature.Clinical, [C("ICD10", "F32", null, null), C("ICD11", "6A70", null, null)]),
        new("EPI", "HLTH", "الصرع", "Epilepsy", DiagnosisNature.Clinical, [C("ICD10", "G40", null, null), C("ICD11", "8A60", null, null)]),
        new("CHRON", "HLTH", "حالة صحية مزمنة أخرى", "Other chronic condition", DiagnosisNature.Clinical, []),
        new("MULTI", "MD", "الإعاقات المتعددة", "Multiple disabilities", DiagnosisNature.Clinical, []),
    ];

    private static Code C(string system, string code, string? systemOther, string? labelEn) => new(system, code, systemOther, labelEn);
}
