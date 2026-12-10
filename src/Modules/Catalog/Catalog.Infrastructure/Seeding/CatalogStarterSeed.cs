using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// The BRD's examples (plans/educational-foundation/seed-data.md), created once as unreviewed definitions when
/// <c>Seed:CatalogStarter</c> is true (decision D9). Arabic terms are proposals for a specialist to confirm.
/// Skills' subject and grade equivalents live in Education and are left for administrators to set.
/// </summary>
internal static class CatalogStarterSeed
{
    public static IReadOnlyList<SeedDefinition> Items { get; } = Build();

    private static List<SeedDefinition> Build()
    {
        List<SeedDefinition> items = [];

        // Support levels.
        foreach ((string code, string ar, string en, string dAr, string dEn) in new[]
        {
            ("IND", "مستقل", "Independent", "يؤدي الأنشطة دون مساعدة إضافية", "Performs activities without additional assistance"),
            ("MIN", "دعم بسيط", "Minimal Support", "يحتاج إلى توجيه من حين لآخر", "Requires occasional guidance"),
            ("MOD", "دعم متوسط", "Moderate Support", "يحتاج إلى مساعدة منتظمة", "Requires regular assistance"),
            ("SUB", "دعم كبير", "Substantial Support", "يحتاج إلى مساعدة متكررة ومنظمة", "Requires frequent and structured assistance"),
            ("INTS", "دعم مكثف", "Intensive Support", "يحتاج إلى مساعدة واسعة ومستمرة", "Requires extensive and continuous assistance"),
        })
        {
            items.Add(new(C.SupportLevel, code, ar, en) { DescriptionAr = dAr, DescriptionEn = dEn });
        }

        // Professional specializations.
        foreach ((string code, string ar, string en) in new[]
        {
            ("SET", "معلم تربية خاصة", "Special Education Teacher"),
            ("AUT", "أخصائي توحد", "Autism Specialist"),
            ("LDS", "أخصائي صعوبات تعلم", "Learning Disabilities Specialist"),
            ("IDS", "أخصائي إعاقة ذهنية", "Intellectual Disabilities Specialist"),
            ("SLP", "أخصائي نطق وتخاطب", "Speech & Language Therapist"),
            ("OT", "أخصائي علاج وظيفي", "Occupational Therapist"),
            ("PT", "أخصائي علاج طبيعي", "Physical Therapist"),
            ("BEH", "أخصائي تعديل سلوك", "Behavioral Specialist"),
            ("PSY", "أخصائي نفسي", "Psychologist"),
            ("SW", "أخصائي اجتماعي", "Social Worker"),
            ("VOC", "أخصائي تأهيل مهني", "Vocational Specialist"),
            ("EIS", "أخصائي تدخل مبكر", "Early Intervention Specialist"),
        })
        {
            items.Add(new(C.Specialization, code, ar, en));
        }

        // Developmental domains.
        foreach ((string code, string ar, string en) in new[]
        {
            ("COG", "النمو المعرفي", "Cognitive Development"),
            ("ACD", "النمو الأكاديمي", "Academic Development"),
            ("RL", "اللغة الاستقبالية", "Receptive Language"),
            ("EL", "اللغة التعبيرية", "Expressive Language"),
            ("SOC", "النمو الاجتماعي", "Social Development"),
            ("EMO", "النمو الانفعالي", "Emotional Development"),
            ("BEH", "النمو السلوكي", "Behavioral Development"),
            ("FM", "المهارات الحركية الدقيقة", "Fine Motor Development"),
            ("GM", "المهارات الحركية الكبرى", "Gross Motor Development"),
            ("ADP", "السلوك التكيفي", "Adaptive Development"),
            ("SNS", "المعالجة الحسية", "Sensory Processing"),
            ("VOC", "النمو المهني", "Vocational Development"),
            ("FC", "التواصل الوظيفي", "Functional Communication"),
        })
        {
            items.Add(new(C.Domain, code, ar, en));
        }

        // Skill categories, under their domain.
        foreach ((string code, string domain, string ar, string en) in new[]
        {
            ("ADP-HYG", "ADP", "النظافة الشخصية", "Personal Hygiene"),
            ("ADP-SC", "ADP", "العناية بالذات", "Self-Care"),
            ("ADP-COM", "ADP", "الاستقلالية في المجتمع", "Community Independence"),
            ("FC-INS", "FC", "اتباع التعليمات", "Following Instructions"),
            ("FC-REQ", "FC", "الطلب", "Requesting"),
            ("ACD-NUM", "ACD", "المفاهيم العددية", "Numeracy"),
            ("SOC-INI", "SOC", "المبادرة الاجتماعية", "Social Initiation"),
            ("FM-TOOL", "FM", "استخدام الأدوات", "Tool Use"),
            ("COG-ATT", "COG", "الانتباه", "Attention"),
            ("VOC-WRK", "VOC", "عادات العمل", "Work Habits"),
        })
        {
            items.Add(new(C.SkillCategory, code, ar, en) { Parent = domain, ParentType = C.Domain });
        }

        // Functional Communication levels.
        string[] ordinalsAr = ["الأول", "الثاني", "الثالث", "الرابع", "الخامس"];
        (string Ar, string En)[] levels =
        [
            ("يُظهر تواصلًا مقصودًا", "Demonstrates intentional communication"),
            ("يعبّر عن احتياجاته الأساسية بوسائل مناسبة له", "Communicates basic needs using accessible methods"),
            ("ينقل رسائل بسيطة", "Communicates simple messages"),
            ("يشارك في تبادلات تواصلية منظمة", "Participates in structured communication exchanges"),
            ("يتواصل بفاعلية في مواقف مختلفة", "Communicates effectively across different situations"),
        ];
        for (int i = 0; i < levels.Length; i++)
        {
            items.Add(new(C.DevelopmentalLevel, $"FC-L{i + 1}", $"المستوى {ordinalsAr[i]}", $"Level {i + 1}")
            {
                Parent = "FC",
                ParentType = C.Domain,
                DescriptionAr = levels[i].Ar,
                DescriptionEn = levels[i].En,
                Attributes = new JsonObject { ["expectedAbilities"] = Localized(levels[i].Ar, levels[i].En) },
            });
        }

        // Evaluation scales.
        items.Add(Scale("ACH-5", "مقياس الإنجاز الخماسي", "Five-level achievement scale", "Achievement",
            Level(0, "NOT_ACHIEVED", "لم يتحقق", "Not Achieved"), Level(1, "EMERGING", "ناشئ", "Emerging"),
            Level(2, "DEVELOPING", "نامٍ", "Developing"), Level(3, "PROFICIENT", "متمكن", "Proficient"),
            Level(4, "MASTERED", "متقن", "Mastered", mastery: true)));
        items.Add(Scale("IND-3", "مقياس الاستقلالية الثلاثي", "Three-level independence scale", "Independence",
            Level(1, "FULL_ASSIST", "مساعدة كاملة", "Full Assistance"), Level(2, "PARTIAL_ASSIST", "مساعدة جزئية", "Partial Assistance"),
            Level(3, "INDEPENDENT", "مستقل", "Independent", mastery: true)));
        items.Add(Scale("BIN", "مقياس تحقق / لم يتحقق", "Achieved / not achieved", "Achievement",
            Level(0, "NOT_ACHIEVED", "لم يتحقق", "Not Achieved"), Level(1, "ACHIEVED", "تحقق", "Achieved", mastery: true)));
        items.Add(Scale("RATE-5", "التقدير الرقمي من 1 إلى 5", "Rating 1 to 5", "Achievement",
            Level(1, "R1", "1", "1"), Level(2, "R2", "2", "2"), Level(3, "R3", "3", "3"),
            Level(4, "R4", "4", "4", mastery: true), Level(5, "R5", "5", "5", mastery: true)));
        // The school's weak / medium / good scale (diagnosis plan E9): good is mastery.
        items.Add(Scale("WMG-3", "مقياس ضعيف / متوسط / جيد", "Weak / medium / good", "Achievement",
            Level(1, "WEAK", "ضعيف", "Weak"), Level(2, "MEDIUM", "متوسط", "Medium"), Level(3, "GOOD", "جيد", "Good", mastery: true)));
        // The physical therapist's present / mild / absent rating of body deformities (metrics.md): absent is mastery.
        items.Add(Scale("DEF-3", "مقياس ظاهرة / بسيطة / لا توجد", "Present / mild / absent", "Achievement",
            Level(1, "PRESENT", "ظاهرة", "Present"), Level(2, "MILD", "بسيطة", "Mild"), Level(3, "ABSENT", "لا توجد", "Absent", mastery: true)));

        // Measurement methods: level kinds use a scale, quantitative kinds a unit.
        foreach ((string code, string ar, string en, string kind, string? scale, string? unit) in new (string, string, string, string, string?, string?)[]
        {
            ("ACH", "مستوى الإنجاز", "Achievement Level", "AchievementLevel", "ACH-5", null),
            ("INDL", "مستوى الاستقلالية", "Independence Level", "IndependenceLevel", "IND-3", null),
            ("PCT", "النسبة المئوية", "Percentage", "Percentage", null, "Percent"),
            ("FREQ", "التكرار", "Frequency", "Frequency", null, "Count"),
            ("DUR", "المدة", "Duration", "Duration", null, "Minutes"),
            ("TRIAL", "المحاولات", "Trial-Based", "TrialBased", null, "Trials"),
            ("BIN", "تحقق / لم يتحقق", "Binary", "Binary", "BIN", null),
            ("RATE", "التقدير الرقمي", "Numerical Rating", "NumericalRating", "RATE-5", null),
            ("TASK", "إنجاز خطوات المهمة", "Task Completion", "TaskCompletion", null, "Steps"),
            ("RT", "زمن الاستجابة", "Response Time", "ResponseTime", null, "Seconds"),
        })
        {
            JsonObject attributes = new()
            {
                ["kind"] = kind,
                ["dimension"] = kind == "IndependenceLevel" ? "Independence" : "Achievement",
            };
            if (scale is not null)
            {
                attributes["scale"] = $"@{C.EvaluationScale}:{scale}";
            }

            if (unit is not null)
            {
                attributes["unit"] = unit;
            }

            items.Add(new(C.MeasurementMethod, code, ar, en) { Attributes = attributes });
        }

        // Example skills.
        foreach ((string code, string category, string ar, string en, string method, string masteryAr, string masteryEn) in new[]
        {
            ("FC-001", "FC-INS", "ينفذ تعليمة من خطوة واحدة", "Follow a one-step instruction", "TRIAL", "4 من 5 محاولات", "4 of 5 trials"),
            ("FC-002", "FC-REQ", "يطلب المساعدة", "Request assistance", "TRIAL", "باستقلالية في 4 من 5 فرص", "Independently in 4 of 5 opportunities"),
            ("ACD-001", "ACD-NUM", "يتعرف على الأعداد من 1 إلى 10", "Recognize numbers 1–10", "PCT", "9 من 10 (90%)", "9 of 10 (90%)"),
            ("SOC-001", "SOC-INI", "يبادر بالتحية", "Initiate a greeting", "TRIAL", "4 من 5 فرص", "4 of 5 opportunities"),
            ("ADP-001", "ADP-HYG", "يغسل يديه باستقلالية", "Wash hands independently", "TASK", "جميع الخطوات دون مساعدة", "All steps without assistance"),
            ("FM-001", "FM-TOOL", "يستخدم المقص بأمان", "Use scissors safely", "BIN", "يُكمل نشاط قص محددًا بأمان", "Completes a defined cutting activity safely"),
            ("COG-001", "COG-ATT", "يحافظ على الانتباه", "Maintain attention", "DUR", "10 دقائق", "10 minutes"),
            ("VOC-001", "VOC-WRK", "ينظم أدوات العمل", "Organize work materials", "TASK", "باستقلالية", "Independently"),
        })
        {
            items.Add(new(C.Skill, code, ar, en)
            {
                Parent = category,
                ParentType = C.SkillCategory,
                Attributes = new JsonObject
                {
                    ["observableBehavior"] = Localized(ar, en),
                    ["mastery"] = new JsonObject { ["text"] = Localized(masteryAr, masteryEn) },
                },
                Links = new Dictionary<string, IReadOnlyList<string>> { ["methods"] = [method] },
            });
        }

        // Assessment types: all educational; formal diagnostic types are added by specialists.
        foreach ((string code, string ar, string en) in new[]
        {
            ("INIT", "التقييم المبدئي", "Initial Assessment"),
            ("ACAD", "التقييم الأكاديمي", "Academic Assessment"),
            ("BEHV", "التقييم السلوكي", "Behavioral Assessment"),
            ("SLA", "تقييم النطق واللغة", "Speech & Language Assessment"),
            ("OTA", "تقييم العلاج الوظيفي", "Occupational Therapy Assessment"),
            ("ADPT", "تقييم المهارات التكيفية", "Adaptive Skills Assessment"),
            ("SOCA", "تقييم المهارات الاجتماعية", "Social Skills Assessment"),
            ("SENS", "التقييم الحسي", "Sensory Assessment"),
            ("VOCA", "التقييم المهني", "Vocational Assessment"),
            ("PERI", "التقييم الدوري", "Periodic Assessment"),
            ("TRANS", "تقييم الانتقال", "Transition Assessment"),
            ("FINAL", "التقييم الختامي", "Final Assessment"),
        })
        {
            items.Add(new(C.AssessmentType, code, ar, en)
            {
                Attributes = new JsonObject { ["nature"] = "Educational", ["purpose"] = Localized(ar, en), ["onDemand"] = code != "PERI" },
            });
        }

        // Intervention types and teaching strategies come before plan types, which link to them.
        foreach ((string code, string ar, string en) in new[]
        {
            ("SLT", "علاج النطق والتخاطب", "Speech & Language Therapy"),
            ("OT", "العلاج الوظيفي", "Occupational Therapy"),
            ("PT", "العلاج الطبيعي", "Physical Therapy"),
            ("BEH", "التدخل السلوكي", "Behavioral Intervention"),
            ("ACR", "العلاج الأكاديمي", "Academic Remediation"),
            ("SST", "التدريب على المهارات الاجتماعية", "Social Skills Training"),
            ("DLS", "التدريب على مهارات الحياة اليومية", "Daily Living Skills Training"),
            ("SNS", "الدعم الحسي", "Sensory Support"),
            ("VOT", "التدريب المهني", "Vocational Training"),
            ("FCT", "التدريب على التواصل الوظيفي", "Functional Communication Training"),
        })
        {
            items.Add(new(C.InterventionType, code, ar, en) { Attributes = new JsonObject { ["deliveryMethod"] = "Both" } });
        }

        foreach ((string code, string ar, string en) in new[]
        {
            ("TA", "تحليل المهمة", "Task Analysis"),
            ("MOD", "النمذجة", "Modeling"),
            ("VS", "الدعائم البصرية", "Visual Supports"),
            ("PRM", "التلقين", "Prompting"),
            ("PF", "الإخفاء التدريجي للتلقين", "Prompt Fading"),
            ("PR", "التعزيز الإيجابي", "Positive Reinforcement"),
            ("ST", "التعليم المنظم", "Structured Teaching"),
            ("SS", "القصص الاجتماعية", "Social Stories"),
            ("PBL", "التعلم القائم على اللعب", "Play-Based Learning"),
            ("NET", "التعليم في البيئة الطبيعية", "Natural Environment Teaching"),
        })
        {
            items.Add(new(C.TeachingStrategy, code, ar, en));
        }

        foreach ((string code, string ar, string en, string? intervention) in new (string, string, string, string?)[]
        {
            ("IEP", "الخطة التربوية الفردية", "Individualized Education Program (IEP)", null),
            ("ACAD", "الخطة الأكاديمية", "Academic Plan", "ACR"),
            ("BIP", "خطة تعديل السلوك", "Behavior Intervention Plan", "BEH"),
            ("SLP", "خطة النطق والتخاطب", "Speech & Language Plan", "SLT"),
            ("OTP", "خطة العلاج الوظيفي", "Occupational Therapy Plan", "OT"),
            ("PTP", "خطة العلاج الطبيعي", "Physical Therapy Plan", "PT"),
            ("SOCP", "خطة المهارات الاجتماعية", "Social Skills Plan", "SST"),
            ("LIFE", "خطة المهارات الحياتية", "Life Skills Plan", "DLS"),
            ("SENS", "خطة الدعم الحسي", "Sensory Support Plan", "SNS"),
            ("VOCP", "الخطة المهنية", "Vocational Plan", "VOT"),
            ("TRANS", "خطة الانتقال", "Transition Plan", null),
        })
        {
            items.Add(new(C.PlanType, code, ar, en)
            {
                Attributes = new JsonObject { ["role"] = code == "IEP" ? "Overarching" : "Component" },
                Links = intervention is null ? null : new Dictionary<string, IReadOnlyList<string>> { ["interventions"] = [intervention] },
            });
        }

        // Assistive tool categories and example tools.
        foreach ((string code, string ar, string en) in new[]
        {
            ("COMM", "أدوات التواصل", "Communication Tools"),
            ("VIS", "الدعائم البصرية", "Visual Supports"),
            ("SENS", "الأدوات الحسية", "Sensory Tools"),
            ("ACAD", "الأدوات الأكاديمية", "Academic Tools"),
            ("MOTOR", "أدوات الدعم الحركي", "Motor Support"),
            ("ACCESS", "أدوات الوصول", "Accessibility Tools"),
            ("DAILY", "أدوات الحياة اليومية", "Daily Living Tools"),
            ("DIGITAL", "الموارد الرقمية", "Digital Resources"),
        })
        {
            items.Add(new(C.AssistiveToolCategory, code, ar, en));
        }

        foreach ((string code, string category, string ar, string en) in new[]
        {
            ("BOARD", "COMM", "لوحة التواصل", "Communication Board"),
            ("AAC", "COMM", "جهاز التواصل البديل والمعزز", "AAC Device"),
            ("VSCHED", "VIS", "الجدول البصري", "Visual Schedule"),
            ("PCARDS", "VIS", "البطاقات المصورة", "Picture Cards"),
        })
        {
            items.Add(new(C.AssistiveTool, code, ar, en) { Parent = category, ParentType = C.AssistiveToolCategory });
        }

        // The Diagnosis module's starter evaluation metrics, after the domains and scales they use.
        EvaluationMetricSeed.AddTo(items);
        return items;
    }

    private static JsonObject Localized(string ar, string en) => new() { ["ar"] = ar, ["en"] = en };

    private static JsonObject Level(int value, string code, string ar, string en, bool mastery = false) =>
        new() { ["value"] = value, ["code"] = code, ["nameAr"] = ar, ["nameEn"] = en, ["meetsMastery"] = mastery };

    private static SeedDefinition Scale(string code, string ar, string en, string dimension, params JsonObject[] levels) =>
        new(C.EvaluationScale, code, ar, en) { Attributes = new JsonObject { ["dimension"] = dimension, ["levels"] = new JsonArray(levels) } };
}
