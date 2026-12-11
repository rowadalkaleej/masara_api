using Diagnosis.Domain;
using Diagnosis.Domain.Definitions;

namespace Diagnosis.Infrastructure.Seeding;

/// <summary>
/// The starter catalogue of plans/diagnosis (A9, R9): the Ministry category list (DX4), the diagnoses of
/// diagnoses.md §3 with their codes, sub-types, severity scales and report fields (chronic conditions without
/// medication, DX12; no giftedness, DX13), the instruments of §4, Noor categories, and the evaluation metrics of
/// metrics.md linked by Catalog skill code, and the default disciplines, evaluation types, 0–10 rating and
/// domain disciplines of revision-2.md. Autism, ADHD, specific learning disability and intellectual disability
/// are active (E12); the rest are seeded inactive. Everything is unreviewed until a specialist reviews it. Codes are
/// reference values to be checked by a qualified specialist.
/// </summary>
internal static class DiagnosisStarterData
{
    internal sealed record Category(string Code, string Ar, string En);

    internal sealed record Dx(
        string Code, string Category, string Ar, string En, bool Active, DiagnosisCode[] Codes, DiagnosisSubtype[] Subtypes, SeverityScale[] Scales,
        ReportField[] Fields, bool Formal = true, bool Composite = false);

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

    public static readonly (string Code, string Ar, string En)[] NoorCategories =
    [
        ("ID", "إعاقة فكرية", "Intellectual disability"),
        ("LD", "صعوبات تعلم", "Learning disabilities"),
        ("AUT", "اضطراب طيف التوحد", "Autism"),
        ("ADHD", "اضطراب فرط الحركة وتشتت الانتباه", "ADHD"),
        ("DEAF", "صم", "Deaf"),
        ("HOH", "ضعاف سمع", "Hard of hearing"),
        ("BLIND", "مكفوفون", "Blind"),
        ("LV", "ضعاف بصر", "Low vision"),
        ("PHY", "إعاقة جسمية وصحية", "Physical and health disability"),
        ("COMM", "اضطرابات التواصل", "Communication disorders"),
        ("EBD", "اضطرابات سلوكية وانفعالية", "Emotional and behavioural disorders"),
        ("DB", "صمم وكف بصر", "Deafblindness"),
        ("MULTI", "إعاقات متعددة", "Multiple disabilities"),
    ];

    public static readonly (string Code, string Ar, string En)[] Instruments =
    [
        ("SB5", "ستانفورد بينيه الصورة الخامسة", "Stanford-Binet 5"),
        ("WISC5", "مقياس وكسلر لذكاء الأطفال الإصدار الخامس", "WISC-V"),
        ("LEITER3", "مقياس ليتر الثالث", "Leiter-3"),
        ("VINELAND3", "مقياس فاينلاند للسلوك التكيفي الثالث", "Vineland-3"),
        ("ABAS3", "نظام تقييم السلوك التكيفي الثالث", "ABAS-3"),
        ("BAYLEY4", "مقياس بايلي الرابع", "Bayley-4"),
        ("GRIFFITHS3", "مقياس جريفيث الثالث", "Griffiths III"),
        ("DENVER2", "اختبار دنفر الثاني", "Denver II"),
        ("ADOS2", "جدول الملاحظة التشخيصية للتوحد ADOS-2", "ADOS-2"),
        ("ADIR", "المقابلة التشخيصية للتوحد المعدلة ADI-R", "ADI-R"),
        ("CARS2", "مقياس تقدير التوحد الطفولي CARS-2", "CARS-2"),
        ("GARS3", "مقياس جيليام لتقدير التوحد GARS-3", "GARS-3"),
        ("MCHAT", "قائمة المسح المعدلة للتوحد M-CHAT-R/F", "M-CHAT-R/F"),
        ("SP2", "الملف الحسي الثاني", "Sensory Profile 2"),
        ("CONNERS4", "مقياس كونرز الرابع", "Conners 4"),
        ("VANDERBILT", "مقياس فاندربلت", "Vanderbilt"),
        ("ADHDRS5", "مقياس تقدير فرط الحركة الخامس", "ADHD Rating Scale-5"),
        ("CELF5", "التقييم السريري لأساسيات اللغة CELF-5", "CELF-5"),
        ("PLS5", "مقياس اللغة لمرحلة ما قبل المدرسة PLS-5", "PLS-5"),
        ("GFTA3", "اختبار جولدمان فريستو للنطق GFTA-3", "GFTA-3"),
        ("ARTIC-AR", "اختبار النطق العربي", "Arabic articulation test"),
        ("SSI4", "أداة شدة التأتأة SSI-4", "SSI-4"),
        ("CCC2", "قائمة تواصل الأطفال CCC-2", "CCC-2"),
        ("WIAT4", "اختبار وكسلر للتحصيل الفردي الرابع", "WIAT-4"),
        ("WJ4", "اختبارات وودكوك جونسون الرابعة", "Woodcock-Johnson IV"),
        ("CTOPP2", "الاختبار الشامل للمعالجة الصوتية CTOPP-2", "CTOPP-2"),
        ("MOE-LD", "اختبارات الوزارة التشخيصية لصعوبات التعلم", "Ministry learning disabilities tests"),
        ("AUDIO", "قياس السمع بالنغمة النقية", "Pure-tone audiometry"),
        ("ABR", "استجابة جذع الدماغ السمعية ABR", "ABR"),
        ("OAE", "الانبعاثات الصوتية للأذن OAE", "OAE"),
        ("VISION", "حدة البصر ومجاله", "Visual acuity and field"),
        ("GMFCS", "نظام تصنيف الوظائف الحركية الكبرى GMFCS", "GMFCS"),
        ("MACS", "نظام تصنيف القدرة اليدوية MACS", "MACS"),
        ("CFCS", "نظام تصنيف وظيفة التواصل CFCS", "CFCS"),
        ("EDACS", "نظام تصنيف القدرة على الأكل والشرب EDACS", "EDACS"),
        ("GENETIC", "الفحص الجيني (كروموسومات، مصفوفة، إكسوم)", "Karyotype, microarray, exome"),
    ];

    /// <summary>A metric link: <c>Diagnosis</c> null is the shared core. With a <c>Unit</c> the item is a number
    /// with a target (<c>Threshold</c>); without one it is rated on the 0–10 rating. The discipline is the default of
    /// the item's domain.</summary>
    internal sealed record Metric(string? Diagnosis, string Skill, Respondent Respondent, string? Unit = null, decimal? Threshold = null, bool HigherIsBetter = true);

    /// <summary>A default discipline (revision-2.md C1).</summary>
    internal sealed record DisciplineSeed(string Code, string Ar, string En, bool NeedsSubject = false);

    public static readonly DisciplineSeed[] Disciplines =
    [
        new("PSY", "الأخصائي النفسي", "Psychology"),
        new("SLT", "النطق واللغة", "Speech and language"),
        new("OT", "العلاج الوظيفي", "Occupational therapy"),
        new("PT", "العلاج الطبيعي", "Physical therapy"),
        new("SPED", "التربية الخاصة", "Special education"),
        new("SUBJ", "معلم المادة", "Subject teacher", NeedsSubject: true),
        new("BEH", "تعديل السلوك", "Behaviour"),
    ];

    public static readonly (string Code, EvaluationPurpose Purpose, string Ar, string En)[] EvaluationTypes =
    [
        ("INITIAL", EvaluationPurpose.Initial, "التقييم المبدئي", "Initial"),
        ("PERIODIC", EvaluationPurpose.Review, "التقييم الدوري", "Periodic"),
        ("FINAL", EvaluationPurpose.Other, "التقييم الختامي", "Final"),
    ];

    /// <summary>The 0–10 rating meanings (Q1, editable).</summary>
    public static IReadOnlyList<(int Value, string Ar, string En)> RatingLevels { get; } =
    [
        .. Enumerable.Range(RatingLevel.Lowest, RatingLevel.Highest - RatingLevel.Lowest + 1).Select(v => v switch
        {
            0 => (v, "لم تظهر المهارة بعد", "Not shown yet"),
            <= 3 => (v, "يؤديها بمساعدة كاملة", "With full help"),
            <= 6 => (v, "يؤديها بمساعدة جزئية", "With partial help"),
            <= 9 => (v, "يؤديها غالباً بمفرده مع تذكير", "Mostly on own, with reminders"),
            _ => (v, "متقنة ويؤديها باستقلالية", "Mastered, independent"),
        }),
    ];

    /// <summary>Who assesses each Catalog domain by default (revision-2.md C4).</summary>
    public static readonly (string Domain, string Discipline)[] DomainDisciplines =
    [
        ("COG", "PSY"), ("SOC", "PSY"), ("EMO", "PSY"),
        ("RL", "SLT"), ("EL", "SLT"), ("FC", "SLT"),
        ("FM", "OT"), ("SNS", "OT"),
        ("GM", "PT"),
        ("BEH", "BEH"),
        ("ADP", "SPED"), ("VOC", "SPED"),
        ("ACD", "SUBJ"),
    ];

    /// <summary>Items that are not in the core, as diagnoses use them.</summary>
    private static readonly Metric[] Extra =
    [
        new(null, "EVS-INIT", Respondent.Staff), new(null, "EVS-JATT", Respondent.Staff), new(null, "EVS-REP", Respondent.Staff),
        new(null, "EVS-COLOUR", Respondent.Staff), new(null, "EVS-OWNNAME", Respondent.Staff), new(null, "EVS-SIGNS", Respondent.Staff),
        new(null, "EVS-LSND", Respondent.Staff), new(null, "EVS-SPELL", Respondent.Staff), new(null, "EVS-ORGW", Respondent.Staff),
        new(null, "EVS-PLACE", Respondent.Staff), new(null, "EVS-FACTS", Respondent.Staff), new(null, "EVS-WORDP", Respondent.Staff),
        new(null, "EVS-ONTASK", Respondent.Staff), new(null, "EVS-FINISH", Respondent.Staff), new(null, "EVS-IMPULSE", Respondent.Both),
        new(null, "EVS-FLUENT", Respondent.Staff), new(null, "EVS-INTEL", Respondent.Staff, "%", 80), new(null, "EVS-CTURN", Respondent.Staff),
        new(null, "EVS-DETECT", Respondent.Staff), new(null, "EVS-DISCRIM", Respondent.Staff), new(null, "EVS-AUDWD", Respondent.Staff),
        new(null, "EVS-SIGNLANG", Respondent.Staff), new(null, "EVS-LIPREAD", Respondent.Staff), new(null, "EVS-AIDCARE", Respondent.Both),
        new(null, "EVS-BRAILLE", Respondent.Staff), new(null, "EVS-TOUCHID", Respondent.Staff), new(null, "EVS-OM", Respondent.Staff),
        new(null, "EVS-CANE", Respondent.Staff), new(null, "EVS-SIT", Respondent.Staff), new(null, "EVS-TRANSFER", Respondent.Staff),
        new(null, "EVS-ADTOOL", Respondent.Both), new(null, "EVS-ACCEPTC", Respondent.Staff), new(null, "EVS-COOP", Respondent.Staff),
    ];

    public static IReadOnlyList<Dx> Diagnoses { get; } = BuildDiagnoses();

    /// <summary>Every metric link, core first.</summary>
    public static IReadOnlyList<Metric> Metrics { get; } = BuildMetrics();

    /// <summary>The Catalog skill codes the metrics use.</summary>
    public static IReadOnlyList<string> SkillCodes { get; } = [.. Metrics.Select(m => m.Skill).Distinct()];

    private static List<Metric> BuildMetrics()
    {
        List<Metric> list = [];
        const Respondent S = Respondent.Staff, P = Respondent.Both;

        // The standard core (revision-2.md C4): P = the parent answers too (E1).
        foreach ((string skill, Respondent who) in new[]
        {
            ("EVS-MATCH", S), ("EVS-SORT", S), ("EVS-ATTN5", S), ("EVS-RECALL3", S), ("EVS-PUZZ4", S),
            ("EVS-NAME", S), ("EVS-INS1", S), ("EVS-INS2", S), ("EVS-POINT", S), ("EVS-WHQ", S),
            ("EVS-NAMEO", S), ("EVS-SENT3", S), ("EVS-SOUNDS", S), ("EVS-DESC", S),
            ("EVS-REQ", P), ("EVS-NEEDS", P), ("EVS-REFUSE", S),
            ("EVS-EYE", S), ("EVS-TURN", S), ("EVS-JOIN", S), ("EVS-GREET", P), ("EVS-IMIT", S),
            ("EVS-FEEL", S), ("EVS-CALM", S), ("EVS-CHANGE", P),
            ("EVS-SEAT", S), ("EVS-RULES", S), ("EVS-WAIT", S),
        })
        {
            list.Add(new(null, skill, who));
        }

        list.Add(new(null, "EVS-EPIS", S, "per day", 1, HigherIsBetter: false));
        foreach ((string skill, Respondent who) in new[]
        {
            ("EVS-GRASP", S), ("EVS-COPY", S), ("EVS-CUT", S), ("EVS-SMALL", S),
            ("EVS-WALK10", S), ("EVS-STAIRS", S), ("EVS-FOOT1", S), ("EVS-BALL", S), ("EVS-POSTURE", S),
            ("EVS-TOILET", P), ("EVS-FEED", P), ("EVS-DRESS", P), ("EVS-WASH", P), ("EVS-DANGER", P),
            ("EVS-TOLER", P), ("EVS-TRACK", S), ("EVS-MESSY", S),
            ("EVS-READWD", S), ("EVS-RCOMP", S), ("EVS-WRITE", S), ("EVS-NUM20", S), ("EVS-ADD10", S),
        })
        {
            list.Add(new(null, skill, who));
        }

        list.Add(new(null, "EVS-WPM", S, "words/min", 60));
        list.Add(new(null, "EVS-TASK3", S));
        list.Add(new(null, "EVS-ORG", S));

        // Items of each diagnosis (metrics.md): core items listed again mark the diagnosis as their source.
        void Add(string diagnosis, params string[] skills)
        {
            foreach (string skill in skills)
            {
                Metric core = list.FirstOrDefault(m => m.Diagnosis is null && m.Skill == skill) ?? Extra.First(m => m.Skill == skill);
                list.Add(core with { Diagnosis = diagnosis });
            }
        }

        string[] autism = ["EVS-INIT", "EVS-JATT", "EVS-EYE", "EVS-TURN", "EVS-REQ", "EVS-CHANGE", "EVS-REP", "EVS-TOLER", "EVS-CALM", "EVS-IMIT"];
        string[] intellectual = ["EVS-COLOUR", "EVS-SORT", "EVS-NUM20", "EVS-OWNNAME", "EVS-DRESS", "EVS-WASH", "EVS-SIGNS", "EVS-GREET", "EVS-TASK3"];
        string[] learning = ["EVS-LSND", "EVS-READWD", "EVS-WPM", "EVS-RCOMP", "EVS-SPELL", "EVS-ORGW", "EVS-PLACE", "EVS-FACTS", "EVS-WORDP"];
        string[] adhd = ["EVS-ONTASK", "EVS-WAIT", "EVS-FINISH", "EVS-ORG", "EVS-INS2", "EVS-IMPULSE"];
        string[] communication = ["EVS-POINT", "EVS-WHQ", "EVS-SENT3", "EVS-SOUNDS", "EVS-INTEL", "EVS-FLUENT", "EVS-CTURN"];
        string[] hearing = ["EVS-DETECT", "EVS-DISCRIM", "EVS-AUDWD", "EVS-SIGNLANG", "EVS-LIPREAD", "EVS-AIDCARE"];
        string[] vision = ["EVS-TRACK", "EVS-BRAILLE", "EVS-TOUCHID", "EVS-OM", "EVS-CANE"];
        string[] physical = ["EVS-SIT", "EVS-TRANSFER", "EVS-WALK10", "EVS-SMALL", "EVS-CUT", "EVS-ADTOOL"];
        string[] behaviour = ["EVS-RULES", "EVS-EPIS", "EVS-FEEL", "EVS-ACCEPTC", "EVS-COOP"];

        Add("ASD", autism);
        Add("ID", intellectual);
        Add("GDD", intellectual);
        Add("SLD", learning);
        Add("ADHD", adhd);
        foreach (string code in new[] { "LANG", "SSD", "STUT", "SPCD", "CAS" })
        {
            Add(code, communication);
        }

        Add("HI", hearing);
        Add("VI", vision);
        Add("DB", [.. hearing, .. vision]);
        foreach (string code in new[] { "CP", "MDYS", "SPB", "DCD", "LIMB" })
        {
            Add(code, physical);
        }

        foreach (string code in new[] { "ODD", "CD", "ANX", "SMUT", "OCD", "TIC", "DEP" })
        {
            Add(code, behaviour);
        }

        return list;
    }


    private static List<Dx> BuildDiagnoses()
    {
        DiagnosisSubtype[] noSubtypes = [];
        SeverityScale[] noScales = [];
        ReportField[] noFields = [];

        ReportField[] behaviourCommon =
        [
            YesNo("FBA_DONE", "أُجري تقييم وظيفي للسلوك", "Functional behaviour assessment done"),
            Date("FBA_DATE", "تاريخ التقييم الوظيفي للسلوك", "Functional behaviour assessment date"),
            YesNo("FOLLOWED", "يتابعه طبيب أو أخصائي نفسي", "Followed by a psychiatrist or psychologist"),
        ];
        ReportField[] physicalCommon =
        [
            Choice("MOBILITY", "التنقل", "Mobility", ("WALKS", "يمشي باستقلالية", "Walks independently"), ("WALKS_AID", "يمشي بأداة مساعدة", "Walks with aid"),
                ("WHEELCHAIR", "يستخدم كرسياً متحركاً", "Wheelchair user"), ("ASSISTED", "يحتاج مساعدة كاملة", "Fully assisted")),
            Text("AIDS", "أدوات التنقل المساعدة", "Mobility aids"),
            Multi("DAILY_HELP", "المساعدة في الحياة اليومية", "Help needed in daily living", ("FEEDING", "الأكل", "Feeding"),
                ("TOILETING", "استخدام الحمام", "Toileting"), ("DRESSING", "اللبس", "Dressing")),
            Text("ACCESS", "احتياجات الوصول في المبنى", "Building access needs"),
        ];
        ReportField[] hearing =
        [
            Number("DB_HL", "متوسط مستوى السمع", "Average hearing level", "dB HL", -10, 130, "Ear"),
            Choice("HL_TYPE", "نوع الفقد السمعي", "Hearing loss type", "Ear", ("CONDUCTIVE", "توصيلي", "Conductive"),
                ("SENSORINEURAL", "حسي عصبي", "Sensorineural"), ("MIXED", "مختلط", "Mixed"), ("ANSD", "اعتلال العصب السمعي", "Auditory neuropathy spectrum")),
            Choice("LATERALITY", "الجهة", "Laterality", ("UNILATERAL", "أحادي", "Unilateral"), ("BILATERAL", "ثنائي", "Bilateral")),
            Choice("ONSET", "بداية الفقد", "Onset", ("CONGENITAL", "خلقي", "Congenital"), ("ACQUIRED", "مكتسب", "Acquired")),
            Choice("SPEECH_ONSET", "قبل أو بعد اكتساب اللغة", "Before or after speech", ("PRELINGUAL", "قبل اكتساب اللغة", "Prelingual"),
                ("POSTLINGUAL", "بعد اكتساب اللغة", "Postlingual")),
            Number("ONSET_AGE", "العمر عند بداية الفقد", "Age at onset", "years", 0, 25),
            Number("FOUND_AGE", "العمر عند الاكتشاف", "Age when identified", "years", 0, 25),
            Choice("DEVICE", "الجهاز", "Device", "Ear", ("NONE", "لا يوجد", "None"), ("HEARING_AID", "سماعة", "Hearing aid"),
                ("COCHLEAR", "زراعة قوقعة", "Cochlear implant"), ("BAHA", "جهاز عظمي", "Bone-anchored device")),
            Date("DEVICE_DATE", "تاريخ التركيب أو الزراعة", "Fitting or implant date"),
            Choice("COMM_MODE", "طريقة التواصل", "Communication mode", ("SPOKEN", "لغة منطوقة", "Spoken language"),
                ("SIGN", "لغة الإشارة السعودية", "Saudi sign language"), ("TOTAL", "التواصل الكلي", "Total communication")),
            Date("AUDIOGRAM", "تاريخ مخطط السمع", "Audiogram date"),
        ];
        // WHO grades, numbered in order (Q3); the band names give the dB range of each grade.
        SeverityScale HearingGrade() => Graded("WHO_HEAR", "درجة الفقد السمعي (منظمة الصحة العالمية)", "WHO hearing grade", "Ear",
            ("MILD", "بسيط (٢٠–٣٤ ديسيبل)", "Mild (20–34 dB)"), ("MODERATE", "متوسط (٣٥–٤٩ ديسيبل)", "Moderate (35–49 dB)"),
            ("MOD_SEVERE", "متوسط الشدة (٥٠–٦٤ ديسيبل)", "Moderately severe (50–64 dB)"), ("SEVERE", "شديد (٦٥–٧٩ ديسيبل)", "Severe (65–79 dB)"),
            ("PROFOUND", "شديد جداً (٨٠–٩٤ ديسيبل)", "Profound (80–94 dB)"), ("COMPLETE", "كلي (٩٥ ديسيبل فأكثر)", "Complete (95 dB or more)"));
        ReportField[] vision =
        [
            Text("ACUITY", "حدة البصر بأفضل تصحيح (6/x)", "Best-corrected visual acuity (6/x)", "Eye"),
            Number("FIELD", "مجال الرؤية", "Visual field", "degrees", 0, 180, "Eye"),
            Choice("VI_CAUSE", "السبب", "Cause", ("ROP", "اعتلال الشبكية للخدج", "Retinopathy of prematurity"), ("ALBINISM", "المهق", "Albinism"),
                ("OPTIC", "العصب البصري", "Optic nerve"), ("CORTICAL", "بصري دماغي", "Cortical"), ("OTHER", "أخرى", "Other")),
            Choice("VI_ONSET", "البداية", "Onset", ("CONGENITAL", "خلقي", "Congenital"), ("ACQUIRED", "مكتسب", "Acquired")),
            Choice("MEDIUM", "وسيلة القراءة", "Reading medium", ("BRAILLE", "برايل", "Braille"), ("LARGE", "خط مكبر", "Large print"),
                ("MAGNIFIER", "خط عادي مع مكبر", "Regular print with magnifier"), ("AUDIO", "صوتي", "Audio")),
            Multi("VI_AIDS", "الأدوات المساعدة", "Aids", ("GLASSES", "نظارة", "Glasses"), ("MAGNIFIER", "مكبر", "Magnifier"),
                ("CCTV", "مكبر إلكتروني", "Video magnifier"), ("CANE", "عصا بيضاء", "White cane")),
            YesNo("OM_SUPPORT", "يحتاج دعم التوجه والحركة", "Orientation and mobility support needed"),
        ];
        SeverityScale VisionGrade() => Graded("WHO_VIS", "درجة ضعف البصر (منظمة الصحة العالمية)", "WHO vision grade", "Eye",
            ("MILD", "بسيط", "Mild"), ("MODERATE", "متوسط", "Moderate"), ("SEVERE", "شديد", "Severe"), ("BLIND", "كف البصر", "Blindness"));

        return
        [
            new("ID", "ID", "الإعاقة الفكرية", "Intellectual disability", true,
                [I10("F70", "بسيطة", "Mild"), I10("F71", "متوسطة", "Moderate"), I10("F72", "شديدة", "Severe"), I10("F73", "شديدة جداً", "Profound"), I10("F79"),
                    I11("6A00.0", "بسيطة", "Mild"), I11("6A00.1", "متوسطة", "Moderate"), I11("6A00.2", "شديدة", "Severe"), I11("6A00.3", "شديدة جداً", "Profound"),
                    I11("6A00.4", "مؤقت", "Provisional"), Dsm("F70"), Dsm("F71"), Dsm("F72"), Dsm("F73")],
                noSubtypes,
                [Graded("SEV", "الشدة", "Severity", null, ("MILD", "بسيطة", "Mild"), ("MODERATE", "متوسطة", "Moderate"),
                    ("SEVERE", "شديدة", "Severe"), ("PROFOUND", "شديدة جداً", "Profound"))],
                [Number("IQ", "درجة الذكاء", "IQ score", null, 0, 200), Text("IQ_TEST", "اختبار الذكاء", "IQ test"),
                    Number("ADAPTIVE", "الدرجة المركبة للسلوك التكيفي", "Adaptive behaviour composite", null, 0, 200),
                    Number("CONCEPTUAL", "الدرجة المعيارية للمجال المفاهيمي", "Conceptual area standard score", null, 0, 200),
                    Number("SOCIAL", "الدرجة المعيارية للمجال الاجتماعي", "Social area standard score", null, 0, 200),
                    Number("PRACTICAL", "الدرجة المعيارية للمجال العملي", "Practical area standard score", null, 0, 200), YesNo("PROVISIONAL", "تشخيص مؤقت", "Provisional")]),
            new("GDD", "NDD", "تأخر النمو الشامل", "Global developmental delay", false,
                [I10("F88"), I11("6A00.4"), Dsm("F88")], noSubtypes, noScales,
                [Multi("DOMAINS", "مجالات التأخر", "Delayed domains", ("GROSS", "الحركة الكبيرة", "Gross motor"), ("FINE", "الحركة الدقيقة", "Fine motor"),
                        ("SPEECH", "النطق واللغة", "Speech and language"), ("COGNITION", "المعرفي", "Cognition"), ("SOCIAL", "الاجتماعي والشخصي", "Social and personal"),
                        ("DAILY", "الحياة اليومية", "Daily living")),
                    Number("FOUND_AGE", "العمر عند الاكتشاف", "Age when found", "years", 0, 10), Date("FULL_DUE", "موعد التقييم الكامل", "Full assessment due by")]),
            new("SLOW", "NDD", "بطء التعلم", "Slow learner (borderline intellectual functioning)", false,
                [new DiagnosisCode("Other", "R41.83", "ICD-10-CM", null, null)], noSubtypes, noScales,
                [Number("IQ", "درجة الذكاء", "IQ score", null, 0, 200), Text("IQ_TEST", "اختبار الذكاء", "IQ test"),
                    Number("GAP", "الفجوة الأكاديمية بالصفوف", "Academic gap in grades", "grades", 0, 12)], Formal: false),
            new("ASD", "ASD", "اضطراب طيف التوحد", "Autism spectrum disorder", true,
                [I10("F84.0", "توحد الطفولة", "Childhood autism"), I10("F84.1", "توحد غير نمطي", "Atypical autism"), I10("F84.5", "متلازمة أسبرجر", "Asperger syndrome"),
                    I10("F84.9"), I11("6A02.0"), I11("6A02.1"), I11("6A02.2"), I11("6A02.3"), I11("6A02.5"), I11("6A02.Z"), Dsm("F84.0")],
                [Sub("WITH_ID", "مع إعاقة فكرية", "With intellectual impairment", "intellect"), Sub("WITHOUT_ID", "دون إعاقة فكرية", "Without intellectual impairment", "intellect"),
                    Sub("WITH_LANG", "مع اضطراب لغوي", "With language impairment", "language"), Sub("WITHOUT_LANG", "دون اضطراب لغوي", "Without language impairment", "language"),
                    Sub("CATATONIA", "مع الجمود الحركي", "With catatonia", "other", multiple: true)],
                [Graded("SOCIAL", "التواصل الاجتماعي", "Social communication", null, ("L1", "يحتاج دعماً", "Requiring support"),
                        ("L2", "يحتاج دعماً كبيراً", "Requiring substantial support"), ("L3", "يحتاج دعماً كبيراً جداً", "Requiring very substantial support")),
                    Graded("RRB", "السلوكيات المقيدة والمتكررة", "Restricted, repetitive behaviours", null, ("L1", "يحتاج دعماً", "Requiring support"),
                        ("L2", "يحتاج دعماً كبيراً", "Requiring substantial support"), ("L3", "يحتاج دعماً كبيراً جداً", "Requiring very substantial support"))],
                [Choice("FUNC_LANG", "اللغة الوظيفية", "Functional language", ("NONE", "لا توجد", "None"), ("WORDS", "كلمات مفردة", "Single words"),
                        ("PHRASES", "عبارات", "Phrases"), ("FLUENT", "كلام طليق", "Fluent speech")),
                    Text("SENSORY", "ملاحظات الملف الحسي", "Sensory profile notes"),
                    Multi("COMM_METHOD", "طريقة التواصل", "Communication method", ("SPEECH", "الكلام", "Speech"), ("SIGNS", "الإشارات", "Signs"),
                        ("PECS", "الصور (بكس)", "Pictures (PECS)"), ("DEVICE", "جهاز تواصل", "Device"))]),
            new("ADHD", "ADHD", "اضطراب فرط الحركة وتشتت الانتباه", "Attention deficit hyperactivity disorder", true,
                [I10("F90.0"), I10("F90.1"), I10("F90.9"), I11("6A05.0", "نمط تشتت الانتباه", "Predominantly inattentive"),
                    I11("6A05.1", "نمط فرط الحركة والاندفاع", "Predominantly hyperactive-impulsive"), I11("6A05.2", "النمط المختلط", "Combined"),
                    Dsm("F90.0"), Dsm("F90.1"), Dsm("F90.2"), Dsm("F90.8"), Dsm("F90.9")],
                [Sub("INATTENTIVE", "نمط تشتت الانتباه الغالب", "Predominantly inattentive", "presentation"),
                    Sub("HYPERACTIVE", "نمط فرط الحركة والاندفاع الغالب", "Predominantly hyperactive-impulsive", "presentation"),
                    Sub("COMBINED", "النمط المختلط", "Combined", "presentation"), Sub("REMISSION", "في حالة هدوء جزئي", "In partial remission", "specifier", multiple: true)],
                [Mms()],
                [Choice("SETTINGS", "أماكن ظهوره", "Settings where seen", ("HOME", "المنزل", "Home"), ("SCHOOL", "المدرسة", "School"), ("BOTH", "كلاهما", "Both")),
                    Multi("RATERS", "المقيِّمون", "Raters of the scales", ("PARENT", "ولي الأمر", "Parent"), ("TEACHER", "المعلم", "Teacher")),
                    YesNo("MEDICATION", "يتناول علاجاً دوائياً", "On medication")]),
            new("SLD", "LD", "صعوبات التعلم المحددة", "Specific learning disability", true,
                [I10("F81.0", "القراءة", "Reading"), I10("F81.1", "التهجئة", "Spelling"), I10("F81.2", "الحساب", "Arithmetic"), I10("F81.3", "مختلطة", "Mixed"),
                    I11("6A03.0"), I11("6A03.1"), I11("6A03.2"), I11("6A03.3"), Dsm("F81.0"), Dsm("F81.81"), Dsm("F81.2")],
                [Sub("READING", "عسر القراءة", "Reading (dyslexia)", "area", multiple: true), Sub("WRITING", "عسر الكتابة", "Written expression (dysgraphia)", "area", multiple: true),
                    Sub("MATH", "عسر الحساب", "Mathematics (dyscalculia)", "area", multiple: true),
                    Sub("R_ACCURACY", "دقة قراءة الكلمات", "Word reading accuracy", "reading", multiple: true), Sub("R_FLUENCY", "طلاقة القراءة", "Reading rate or fluency", "reading", multiple: true),
                    Sub("R_COMPREHENSION", "فهم المقروء", "Reading comprehension", "reading", multiple: true),
                    Sub("W_SPELLING", "الإملاء", "Spelling", "writing", multiple: true), Sub("W_GRAMMAR", "القواعد وعلامات الترقيم", "Grammar and punctuation", "writing", multiple: true),
                    Sub("W_ORGANISATION", "وضوح الكتابة وتنظيمها", "Clarity and organisation", "writing", multiple: true),
                    Sub("M_NUMBER", "الحس العددي", "Number sense", "math", multiple: true), Sub("M_FACTS", "حفظ الحقائق الحسابية", "Memory of arithmetic facts", "math", multiple: true),
                    Sub("M_CALC", "دقة الحساب وطلاقته", "Accurate or fluent calculation", "math", multiple: true),
                    Sub("M_REASONING", "الاستدلال الرياضي", "Mathematical reasoning", "math", multiple: true)],
                [Mms()],
                [Number("IQ", "درجة الذكاء", "IQ score", null, 0, 200),
                    Number("READ_GRADE", "مستوى القراءة (مكافئ صف)", "Reading level (grade equivalent)", "grade", 0, 12),
                    Number("WRITE_GRADE", "مستوى الكتابة (مكافئ صف)", "Writing level (grade equivalent)", "grade", 0, 12),
                    Number("MATH_GRADE", "مستوى الرياضيات (مكافئ صف)", "Mathematics level (grade equivalent)", "grade", 0, 12),
                    Text("SUPPORT_TRIED", "الدعم المقدم قبل التشخيص ومدته", "Support tried before diagnosis and its duration")]),
            new("LANG", "COMM", "اضطراب اللغة", "Language disorder", false,
                [I10("F80.1", "تعبيري", "Expressive"), I10("F80.2", "استقبالي", "Receptive"), I11("6A01.20"), I11("6A01.21"), I11("6A01.23"), Dsm("F80.2")],
                [Sub("RECEPTIVE", "استقبالي", "Receptive", "type"), Sub("EXPRESSIVE", "تعبيري", "Expressive", "type"), Sub("MIXED", "استقبالي وتعبيري", "Both", "type")],
                [Mms()],
                [Choice("LANGUAGES", "اللغات المقيَّمة", "Languages assessed", ("AR", "العربية", "Arabic"), ("EN", "الإنجليزية", "English"), ("BOTH", "كلاهما", "Both")),
                    Number("MLU", "متوسط طول العبارة", "Mean length of utterance", "words", 0, 20), Text("VOCAB", "مستوى المفردات", "Vocabulary level")]),
            new("SSD", "COMM", "اضطراب أصوات الكلام (النطق)", "Speech sound disorder", false,
                [I10("F80.0"), I11("6A01.0"), Dsm("F80.0")],
                [Sub("ARTICULATION", "نطقي", "Articulation", "type"), Sub("PHONOLOGICAL", "فونولوجي", "Phonological", "type")],
                [Mms()],
                [Text("SOUNDS", "الأصوات المتأثرة", "Sounds affected"), Number("INTELLIGIBILITY", "وضوح الكلام", "Intelligibility", "%", 0, 100),
                    Text("STRUCTURAL", "سبب بنيوي", "Structural cause")]),
            new("STUT", "COMM", "التأتأة (اضطراب الطلاقة)", "Childhood-onset fluency disorder (stuttering)", false,
                [I10("F98.5"), I11("6A01.1"), Dsm("F80.81")], noSubtypes, [Mms()],
                [Number("SS_PERCENT", "نسبة المقاطع المتأتأة", "Stuttered syllables", "%", 0, 100), Text("SECONDARY", "السلوكيات الثانوية", "Secondary behaviours"),
                    Number("ONSET_AGE", "العمر عند البداية", "Onset age", "years", 0, 25)]),
            new("SPCD", "COMM", "اضطراب التواصل الاجتماعي (البراغماتي)", "Social (pragmatic) communication disorder", false,
                [I11("6A01.22"), Dsm("F80.82")], noSubtypes, noScales, [YesNo("ASD_RULED_OUT", "استُبعد التوحد", "Autism ruled out")]),
            new("CAS", "COMM", "أبراكسيا الكلام", "Childhood apraxia of speech", false,
                [I10("R48.2")], noSubtypes, [Mms()], [Text("AAC", "التواصل البديل المستخدم", "Augmentative communication used")]),
            new("VOICE", "COMM", "اضطراب الصوت", "Voice disorder", false,
                [I10("R49")], noSubtypes, noScales, [Text("ENT", "تقرير الأنف والأذن والحنجرة", "ENT report")]),
            new("HI", "HI", "الإعاقة السمعية (الصمم وضعف السمع)", "Hearing impairment", false,
                [I10("H90.3", "حسي عصبي ثنائي", "Sensorineural, bilateral"), I10("H90.0", "توصيلي ثنائي", "Conductive, bilateral"),
                    I10("H90.6", "مختلط ثنائي", "Mixed, bilateral"), I10("H91.9"), I11("AB50"), I11("AB51"), I11("AB52")],
                [Sub("DEAF", "أصم", "Deaf", "label"), Sub("HOH", "ضعيف سمع", "Hard of hearing", "label")],
                [HearingGrade()], hearing),
            new("VI", "VI", "الإعاقة البصرية (كف البصر وضعف البصر)", "Visual impairment", false,
                [I10("H54.0"), I10("H54.1"), I10("H54.2"), I11("9D90")],
                [Sub("BLIND", "كفيف", "Blind", "label"), Sub("LOW_VISION", "ضعيف بصر", "Low vision", "label"), Sub("CVI", "ضعف بصري دماغي", "Cortical visual impairment", "label")],
                [VisionGrade()], vision),
            new("DB", "DB", "الصمم وكف البصر", "Deafblindness", false,
                [], noSubtypes, [HearingGrade(), VisionGrade()],
                [.. hearing.Select(Copy), .. vision.Select(Copy),
                    Choice("DB_COMM", "طريقة التواصل الرئيسية", "Main communication method", ("TACTILE", "الإشارة اللمسية", "Tactile sign"),
                        ("BRAILLE", "برايل", "Braille"), ("OBJECTS", "مجسمات مرجعية", "Objects of reference"))]),
            new("CP", "PD", "الشلل الدماغي", "Cerebral palsy", false,
                [I10("G80.0"), I10("G80.1"), I10("G80.2"), I10("G80.3"), I10("G80.4"), I10("G80.8"), I11("8D20"), I11("8D21"), I11("8D22")],
                [Sub("SPASTIC", "تشنجي", "Spastic", "type"), Sub("DYSKINETIC", "خللي الحركة", "Dyskinetic", "type"), Sub("ATAXIC", "ترنحي", "Ataxic", "type"),
                    Sub("MIXED", "مختلط", "Mixed", "type"), Sub("HEMI_R", "شلل نصفي أيمن", "Hemiplegia, right", "parts"), Sub("HEMI_L", "شلل نصفي أيسر", "Hemiplegia, left", "parts"),
                    Sub("DIPLEGIA", "شلل سفلي", "Diplegia", "parts"), Sub("QUADRIPLEGIA", "شلل رباعي", "Quadriplegia", "parts")],
                [Gmfcs("GMFCS", "الحركة الكبرى GMFCS", "Gross motor (GMFCS)"), Gmfcs("MACS", "استخدام اليدين MACS", "Hand use (MACS)"),
                    Gmfcs("CFCS", "التواصل CFCS", "Communication (CFCS)"), Gmfcs("EDACS", "الأكل والشرب EDACS", "Eating and drinking (EDACS)")],
                [Multi("ASSOCIATED", "حالات مصاحبة", "Associated conditions", ("EPILEPSY", "الصرع", "Epilepsy"), ("ID", "إعاقة فكرية", "Intellectual disability"),
                    ("VISION", "البصر", "Vision"), ("HEARING", "السمع", "Hearing")), .. physicalCommon.Select(Copy)]),
            new("MDYS", "PD", "الضمور العضلي", "Muscular dystrophy", false,
                [I10("G71.0"), I11("8C70")],
                [Sub("DUCHENNE", "دوشين", "Duchenne", "type"), Sub("BECKER", "بيكر", "Becker", "type"), Sub("OTHER", "أخرى", "Other", "type")], noScales,
                [YesNo("WALKS", "يمشي", "Walks"), Number("STOP_AGE", "العمر عند توقف المشي", "Age walking stopped", "years", 0, 25), .. physicalCommon.Select(Copy)]),
            new("SPB", "PD", "الصلب المشقوق", "Spina bifida", false,
                [I10("Q05"), I11("LA02")], noSubtypes, noScales,
                [Text("LEVEL", "مستوى الإصابة", "Level of the lesion"), YesNo("SHUNT", "صمام لاستسقاء الدماغ", "Shunt for hydrocephalus"),
                    YesNo("CARE", "يحتاج رعاية المثانة والأمعاء", "Bladder and bowel care needed"), .. physicalCommon.Select(Copy)]),
            new("DCD", "PD", "اضطراب النمو التناسقي", "Developmental coordination disorder", false,
                [I10("F82"), I11("6A04"), Dsm("F82")],
                [Sub("FINE", "حركي دقيق", "Fine motor", "area", multiple: true), Sub("GROSS", "حركي كبير", "Gross motor", "area", multiple: true)], [Mms()], noFields),
            new("LIMB", "PD", "فقد أو بتر طرف", "Limb difference or amputation", false,
                [I10("Z89"), I10("Q71")], noSubtypes, noScales,
                [Text("LIMBS", "الطرف أو الأطراف", "Limb(s)"), YesNo("PROSTHESIS", "طرف صناعي", "Prosthesis"), .. physicalCommon.Select(Copy)]),
            new("DOWN", "GEN", "متلازمة داون", "Down syndrome", false,
                [I10("Q90.0"), I10("Q90.1"), I10("Q90.2"), I10("Q90.9"), I11("LD40.0")],
                [Sub("TRISOMY", "التثلث الصبغي ٢١", "Trisomy 21", "type"), Sub("TRANSLOCATION", "الانتقال الصبغي", "Translocation", "type"),
                    Sub("MOSAIC", "الفسيفسائي", "Mosaic", "type")], noScales,
                [YesNo("KARYOTYPE", "مؤكد بفحص الكروموسومات", "Confirmed by karyotype"),
                    Multi("WATCH", "نقاط صحية للمتابعة", "Health points to watch", ("HEART", "القلب", "Heart"), ("THYROID", "الغدة الدرقية", "Thyroid"),
                        ("HEARING", "السمع", "Hearing"), ("VISION", "البصر", "Vision"), ("NECK", "عدم ثبات الرقبة", "Neck instability"))]),
            new("FRAX", "GEN", "متلازمة الصبغي X الهش", "Fragile X syndrome", false,
                [I10("Q99.2"), I11("LD55")],
                [Sub("FULL", "طفرة كاملة", "Full mutation", "type"), Sub("PRE", "طفرة أولية", "Premutation", "type")], noScales,
                [Text("GENETIC", "تقرير الفحص الجيني", "Genetic test report")]),
            new("PWS", "GEN", "متلازمة برادر ويلي", "Prader-Willi syndrome", false,
                [I10("Q87.1")], noSubtypes, noScales, [Text("FOOD", "قواعد الوصول إلى الطعام في المدرسة", "Food access rules at school")]),
            new("GENO", "GEN", "متلازمة وراثية أخرى", "Other genetic syndrome", false,
                [], noSubtypes, noScales,
                [Text("NAME", "اسم المتلازمة", "Syndrome name", required: true),
                    Choice("TEST", "نوع الفحص", "Test type", ("KARYOTYPE", "الكروموسومات", "Karyotype"), ("MICROARRAY", "المصفوفة", "Microarray"), ("EXOME", "الإكسوم", "Exome")),
                    YesNo("CONFIRMED", "مؤكدة", "Confirmed")]),
            new("ODD", "EBD", "اضطراب التحدي المعارض", "Oppositional defiant disorder", false,
                [I10("F91.3"), I11("6C90"), Dsm("F91.3")], noSubtypes, [Mms()],
                [Choice("SETTINGS", "أماكن ظهوره", "Settings where seen", ("HOME", "المنزل", "Home"), ("SCHOOL", "المدرسة", "School"), ("BOTH", "كلاهما", "Both")),
                    .. behaviourCommon.Select(Copy)]),
            new("CD", "EBD", "اضطراب المسلك", "Conduct disorder", false,
                [I10("F91"), I11("6C91")], noSubtypes, [Mms()],
                [Choice("ONSET", "البداية", "Onset", ("CHILDHOOD", "في الطفولة", "Childhood"), ("ADOLESCENT", "في المراهقة", "Adolescent")), .. behaviourCommon.Select(Copy)]),
            new("ANX", "EBD", "اضطرابات القلق", "Anxiety disorders", false,
                [I10("F93.0", "قلق الانفصال", "Separation anxiety"), I10("F41"), I11("6B05"), I11("6B00"), Dsm("F93.0"), Dsm("F41.1")], noSubtypes, noScales,
                [Text("TYPE", "النوع", "Type"), .. behaviourCommon.Select(Copy)]),
            new("SMUT", "EBD", "الصمت الانتقائي", "Selective mutism", false,
                [I10("F94.0"), I11("6B06"), Dsm("F94.0")], noSubtypes, noScales,
                [Text("SPEAKS_IN", "الأماكن التي يتكلم فيها", "Settings where the child speaks"), .. behaviourCommon.Select(Copy)]),
            new("OCD", "EBD", "اضطراب الوسواس القهري", "Obsessive-compulsive disorder", false,
                [I10("F42"), I11("6B20"), Dsm("F42.2")], noSubtypes, noScales, [.. behaviourCommon.Select(Copy)]),
            new("TIC", "EBD", "اضطراب العرّات ومتلازمة توريت", "Tic disorders and Tourette syndrome", false,
                [I10("F95.2"), I11("8A05.00"), Dsm("F95.2")],
                [Sub("MOTOR", "حركية", "Motor", "type", multiple: true), Sub("VOCAL", "صوتية", "Vocal", "type", multiple: true)], noScales,
                [.. behaviourCommon.Select(Copy)]),
            new("DEP", "EBD", "اضطرابات الاكتئاب", "Depressive disorders", false,
                [I10("F32"), I11("6A70")], noSubtypes, [Mms()], [.. behaviourCommon.Select(Copy)]),
            new("EPI", "HLTH", "الصرع", "Epilepsy", false,
                [I10("G40"), I11("8A60")], noSubtypes, noScales,
                [Text("SEIZURES", "أنواع النوبات", "Seizure types"), Text("FREQUENCY", "تكرار النوبات", "How often"), Date("LAST", "تاريخ آخر نوبة", "Last seizure date"),
                    YesNo("EMERGENCY_MED", "دواء طوارئ في المدرسة", "Emergency medicine at school"), YesNo("PLAN", "خطة طوارئ مرفقة", "Emergency plan attached")]),
            new("CHRON", "HLTH", "حالة صحية مزمنة أخرى", "Other chronic condition", false,
                [], noSubtypes, noScales,
                [Text("NAME", "اسم الحالة", "Condition name", required: true), Text("SCHOOL_ACTION", "ما يجب على المدرسة فعله", "What the school must do"),
                    YesNo("PLAN", "خطة طوارئ مرفقة", "Emergency plan attached")]),
            new("MULTI", "MD", "الإعاقات المتعددة", "Multiple disabilities", false, [], noSubtypes, noScales, noFields, Composite: true),
        ];
    }

    private static DiagnosisCode I10(string code, string? ar = null, string? en = null) => new("ICD10", code, null, ar, en);

    private static DiagnosisCode I11(string code, string? ar = null, string? en = null) => new("ICD11", code, null, ar, en);

    private static DiagnosisCode Dsm(string code) => new("DSM5TR", code, null, null, null);

    private static DiagnosisSubtype Sub(string code, string ar, string en, string group, bool multiple = false) =>
        new(Guid.CreateVersion7(), code, ar, en, group, multiple, true);

    /// <summary>A numbered scale (Q3): values 1..n, each number with its band hint.</summary>
    private static SeverityScale Graded(string code, string ar, string en, string? perSide, params (string Code, string Ar, string En)[] grades) =>
        new(Guid.CreateVersion7(), code, ar, en, 1, grades.Length,
            [.. grades.Select((g, i) => new SeverityLevel(Guid.CreateVersion7(), g.Code, g.Ar, g.En, i + 1, i + 1))], perSide, false, true);

    private static SeverityScale Mms() =>
        Graded("SEV", "الشدة", "Severity", null, ("MILD", "بسيطة", "Mild"), ("MODERATE", "متوسطة", "Moderate"), ("SEVERE", "شديدة", "Severe"));

    private static SeverityScale Gmfcs(string code, string ar, string en) =>
        Graded(code, ar, en, null, ("I", "المستوى الأول", "Level I"), ("II", "المستوى الثاني", "Level II"), ("III", "المستوى الثالث", "Level III"),
            ("IV", "المستوى الرابع", "Level IV"), ("V", "المستوى الخامس", "Level V"));

    private static ReportField Field(string code, string ar, string en, ReportFieldKind kind, string? unit = null, decimal? min = null, decimal? max = null,
        string? perSide = null, bool required = false, params (string Code, string Ar, string En)[] options) =>
        new(Guid.CreateVersion7(), code, ar, en, kind, unit, min, max, perSide, required, true,
            [.. options.Select(o => new ReportFieldOption(Guid.CreateVersion7(), o.Code, o.Ar, o.En, true))]);

    private static ReportField Number(string code, string ar, string en, string? unit, decimal min, decimal max, string? perSide = null) =>
        Field(code, ar, en, ReportFieldKind.Number, unit, min, max, perSide);

    private static ReportField Text(string code, string ar, string en, string? perSide = null, bool required = false) =>
        Field(code, ar, en, ReportFieldKind.Text, perSide: perSide, required: required);

    private static ReportField Date(string code, string ar, string en) => Field(code, ar, en, ReportFieldKind.Date);

    private static ReportField YesNo(string code, string ar, string en) => Field(code, ar, en, ReportFieldKind.YesNo);

    private static ReportField Choice(string code, string ar, string en, params (string, string, string)[] options) =>
        Field(code, ar, en, ReportFieldKind.Choice, options: options);

    private static ReportField Choice(string code, string ar, string en, string perSide, params (string, string, string)[] options) =>
        Field(code, ar, en, ReportFieldKind.Choice, perSide: perSide, options: options);

    private static ReportField Multi(string code, string ar, string en, params (string, string, string)[] options) =>
        Field(code, ar, en, ReportFieldKind.MultiChoice, options: options);

    /// <summary>A shared field list reused by another diagnosis gets ids of its own.</summary>
    private static ReportField Copy(ReportField f) =>
        new(Guid.CreateVersion7(), f.Code, f.NameAr, f.NameEn, f.Kind, f.Unit, f.Min, f.Max, f.PerSide, f.Required, f.IsActive,
            [.. f.Options.Select(o => new ReportFieldOption(Guid.CreateVersion7(), o.Code, o.NameAr, o.NameEn, o.IsActive))]);
}
