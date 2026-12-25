using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// What an IEP and a diagnosis section are filled from, as unreviewed definitions created with the starter seed: the
/// services beside the former intervention types (which <see cref="CatalogStarterSeed"/> creates, because plan types link to
/// them), the accommodations and the tools. The support services and the accommodations that the Ministry's guide names were
/// checked against it, and all of them are in the seed. Which discipline gives each one, and the default session length and
/// number, stay proposals for a specialist to confirm.
/// </summary>
internal static class ServiceCatalogSeed
{
    /// <summary>Accommodations: code, type, Arabic, English.</summary>
    private static readonly (string Code, string Type, string Ar, string En)[] Accommodations =
    [
        ("CUR-CORE", "Curriculum", "التركيز على المهارات الأساسية في المقرر", "Focus on the core skills of the subject"),
        ("CUR-LESS", "Curriculum", "تقليل كمية المحتوى المطلوب", "Less content to cover"),
        ("CUR-SIMPLE", "Curriculum", "تبسيط النصوص والمفاهيم", "Simplified texts and concepts"),
        ("TCH-STEPS", "TeachingMethod", "تقسيم المهمة إلى خطوات صغيرة", "Tasks split into small steps"),
        ("TCH-VISUAL", "TeachingMethod", "الشرح بالصور والوسائل البصرية", "Explanation with pictures and visual aids"),
        ("TCH-REPEAT", "TeachingMethod", "إعادة التعليمات وتبسيطها", "Instructions repeated and simplified"),
        ("ENV-SEAT", "ClassroomEnvironment", "الجلوس في مكان قريب من المعلم", "A seat near the teacher"),
        ("ENV-QUIET", "ClassroomEnvironment", "تقليل المشتتات في الصف", "Fewer distractions in the classroom"),
        ("ENV-ACCESS", "ClassroomEnvironment", "تهيئة الصف لحركة الطالب", "A classroom arranged for the student to move around"),
        ("HW-LESS", "Homework", "تقليل كمية الواجبات", "Less homework"),
        ("HW-TIME", "Homework", "وقت إضافي لتسليم الواجب", "Extra time to hand in homework"),
        ("HW-FORM", "Homework", "حل الواجب بطريقة بديلة", "Homework done in another form"),
        ("TST-TIME", "Tests", "وقت إضافي في الاختبار", "Extra time in tests"),
        ("TST-READ", "Tests", "قراءة أسئلة الاختبار للطالب", "Test questions read to the student"),
        ("TST-ORAL", "Tests", "الإجابة عن الاختبار شفهياً", "Test answers given orally"),
        ("TST-ROOM", "Tests", "أداء الاختبار في مكان هادئ", "Tests taken in a quiet place"),
        ("AT-PRINT", "AssistiveTechnology", "مواد مكبرة أو بطريقة برايل", "Large print or Braille materials"),
        ("AT-SOUND", "AssistiveTechnology", "نظام تضخيم الصوت", "Sound amplification"),
        ("AT-DEVICE", "AssistiveTechnology", "استخدام الحاسب أو الجهاز اللوحي", "Use of a computer or tablet"),
    ];

    /// <summary>Tools: code, discipline, Arabic, English. The retired Diagnosis module's list with its codes and names,
    /// without its genetic test, which is no standardised test and belongs to no discipline.</summary>
    private static readonly (string Code, string Discipline, string Ar, string En)[] Tools =
    [
        ("SB5", "PSY", "ستانفورد بينيه الصورة الخامسة", "Stanford-Binet 5"),
        ("WISC5", "PSY", "مقياس وكسلر لذكاء الأطفال الإصدار الخامس", "WISC-V"),
        ("LEITER3", "PSY", "مقياس ليتر الثالث", "Leiter-3"),
        ("VINELAND3", "PSY", "مقياس فاينلاند للسلوك التكيفي الثالث", "Vineland-3"),
        ("ABAS3", "PSY", "نظام تقييم السلوك التكيفي الثالث", "ABAS-3"),
        ("BAYLEY4", "PSY", "مقياس بايلي الرابع", "Bayley-4"),
        ("GRIFFITHS3", "PSY", "مقياس جريفيث الثالث", "Griffiths III"),
        ("DENVER2", "PSY", "اختبار دنفر الثاني", "Denver II"),
        ("ADOS2", "PSY", "جدول الملاحظة التشخيصية للتوحد ADOS-2", "ADOS-2"),
        ("ADIR", "PSY", "المقابلة التشخيصية للتوحد المعدلة ADI-R", "ADI-R"),
        ("CARS2", "PSY", "مقياس تقدير التوحد الطفولي CARS-2", "CARS-2"),
        ("GARS3", "PSY", "مقياس جيليام لتقدير التوحد GARS-3", "GARS-3"),
        ("MCHAT", "PSY", "قائمة المسح المعدلة للتوحد M-CHAT-R/F", "M-CHAT-R/F"),
        ("SP2", "OT", "الملف الحسي الثاني", "Sensory Profile 2"),
        ("CONNERS4", "BEH", "مقياس كونرز الرابع", "Conners 4"),
        ("VANDERBILT", "BEH", "مقياس فاندربلت", "Vanderbilt"),
        ("ADHDRS5", "BEH", "مقياس تقدير فرط الحركة الخامس", "ADHD Rating Scale-5"),
        ("CELF5", "SLT", "التقييم السريري لأساسيات اللغة CELF-5", "CELF-5"),
        ("PLS5", "SLT", "مقياس اللغة لمرحلة ما قبل المدرسة PLS-5", "PLS-5"),
        ("GFTA3", "SLT", "اختبار جولدمان فريستو للنطق GFTA-3", "GFTA-3"),
        ("ARTIC-AR", "SLT", "اختبار النطق العربي", "Arabic articulation test"),
        ("SSI4", "SLT", "أداة شدة التأتأة SSI-4", "SSI-4"),
        ("CCC2", "SLT", "قائمة تواصل الأطفال CCC-2", "CCC-2"),
        ("WIAT4", "SPED", "اختبار وكسلر للتحصيل الفردي الرابع", "WIAT-4"),
        ("WJ4", "SPED", "اختبارات وودكوك جونسون الرابعة", "Woodcock-Johnson IV"),
        ("CTOPP2", "SLT", "الاختبار الشامل للمعالجة الصوتية CTOPP-2", "CTOPP-2"),
        ("MOE-LD", "SPED", "اختبارات الوزارة التشخيصية لصعوبات التعلم", "Ministry learning disabilities tests"),
        ("AUDIO", "HEAR", "قياس السمع بالنغمة النقية", "Pure-tone audiometry"),
        ("ABR", "HEAR", "استجابة جذع الدماغ السمعية ABR", "ABR"),
        ("OAE", "HEAR", "الانبعاثات الصوتية للأذن OAE", "OAE"),
        ("VISION", "VIS", "حدة البصر ومجاله", "Visual acuity and field"),
        ("GMFCS", "PT", "نظام تصنيف الوظائف الحركية الكبرى GMFCS", "GMFCS"),
        ("MACS", "OT", "نظام تصنيف القدرة اليدوية MACS", "MACS"),
        ("CFCS", "SLT", "نظام تصنيف وظيفة التواصل CFCS", "CFCS"),
        ("EDACS", "OT", "نظام تصنيف القدرة على الأكل والشرب EDACS", "EDACS"),
    ];

    /// <summary>Seeded after the disciplines, which the tools name.</summary>
    public static IReadOnlyList<SeedDefinition> Items { get; } =
    [
        // The resource room, and the social, psychological, technology and medical help of the support services.
        Service("RR", "غرفة المصادر", "Resource room"),
        Service("PSYS", "الخدمات النفسية", "Psychological services"),
        Service("SOCS", "الخدمات الاجتماعية", "Social services"),
        Service("TECH", "خدمات التقنية المساعدة", "Assistive technology services", "Individual"),
        Service("MED", "الخدمات الصحية المدرسية", "School health services", "Individual"),
        .. Accommodations.Select(a => new SeedDefinition(C.Accommodation, a.Code, a.Ar, a.En) { Attributes = new JsonObject { ["type"] = a.Type } }),
        .. Tools.Select(t => new SeedDefinition(C.Tool, t.Code, t.Ar, t.En)
        {
            Attributes = new JsonObject { ["discipline"] = $"@{C.Discipline}:{t.Discipline}" },
        }),
    ];

    /// <summary>A service with the default length and number of sessions every seeded one gets.</summary>
    public static SeedDefinition Service(string code, string ar, string en, string mode = "Both") =>
        new(C.Service, code, ar, en) { Attributes = new JsonObject { ["mode"] = mode, ["sessionMinutes"] = 45, ["sessionsPerWeek"] = 2 } };
}
