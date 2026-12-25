using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// Draft goals and objectives for the seeded skill items: one goal for each skill area, and under it one objective for each
/// of the area's skill items. The wording is a proposal for a specialist to check.
/// </summary>
internal static class ObjectiveCatalogSeed
{
    private const string Arabic = "ARB";
    private const string Mathematics = "MTH";

    /// <summary>The subject of each goal in the Academic domain, by skill area.</summary>
    private static readonly Dictionary<string, string> Subjects = new()
    {
        ["EVA-ACD-READ"] = Arabic,
        ["EVA-ACD-WRIT"] = Arabic,
        ["EVA-ACD-MATH"] = Mathematics,
    };

    /// <summary>Goals: skill area, Arabic, English.</summary>
    private static readonly (string Area, string Ar, string En)[] Goals =
    [
        ("EVA-COG-CON", "أن يستخدم المفاهيم الأساسية والتفكير في أنشطته", "Uses basic concepts and thinking in activities"),
        ("EVA-COG-ATT", "أن ينتبه ويتذكر ما يحتاجه لإنجاز المهمة", "Attends to and remembers what a task needs"),
        ("EVA-RL-UND", "أن يفهم ما يُقال له ويستجيب له", "Understands and responds to what is said"),
        ("EVA-EL-LANG", "أن يعبّر عن أفكاره بالكلمات والجمل", "Expresses ideas in words and sentences"),
        ("EVA-EL-SPCH", "أن يتكلم بوضوح وطلاقة", "Speaks clearly and fluently"),
        ("EVA-FC-USE", "أن يتواصل مع الآخرين في مواقف الحياة اليومية", "Communicates with others in everyday situations"),
        ("EVA-SOC-INT", "أن يتفاعل مع الآخرين بصورة مناسبة", "Interacts with others appropriately"),
        ("EVA-SOC-PLAY", "أن يشارك أقرانه في اللعب والأنشطة", "Takes part in play and activities with peers"),
        ("EVA-EMO-REG", "أن يتعرف على مشاعره ويضبط نفسه", "Recognises feelings and keeps self-control"),
        ("EVA-BEH-CLS", "أن يلتزم بالسلوك المناسب داخل الفصل", "Behaves appropriately in class"),
        ("EVA-FM-HAND", "أن يستخدم يديه بدقة وتآزر", "Uses the hands with precision and coordination"),
        ("EVA-FM-PRE", "أن يكتسب المهارات اللازمة للبدء بالكتابة", "Gains the skills needed to start writing"),
        ("EVA-GM-MOB", "أن يتنقل بأمان واستقلالية", "Moves around safely and independently"),
        ("EVA-GM-BAL", "أن يحافظ على توازنه وقوامه", "Keeps balance and posture"),
        ("EVA-GM-BALL", "أن يتحكم في الكرة أثناء اللعب", "Controls a ball in play"),
        ("EVA-ADP-SELF", "أن يعتني بنفسه باستقلالية", "Takes care of own needs independently"),
        ("EVA-ADP-SAFE", "أن يحافظ على سلامته", "Keeps safe"),
        ("EVA-SNS-RESP", "أن يستجيب للمثيرات الحسية بصورة مناسبة", "Responds appropriately to sensory input"),
        ("EVA-SNS-VIS", "أن يستخدم البصر واللمس في التعلم", "Uses sight and touch to learn"),
        ("EVA-SNS-HEAR", "أن يستخدم السمع في التعلم والتواصل", "Uses listening to learn and communicate"),
        ("EVA-ACD-READ", "أن يقرأ بفهم", "Reads with understanding"),
        ("EVA-ACD-WRIT", "أن يعبّر عن أفكاره كتابةً", "Expresses ideas in writing"),
        ("EVA-ACD-MATH", "أن يستخدم الأعداد والعمليات الحسابية", "Uses numbers and arithmetic"),
        ("EVA-VOC-WORK", "أن يكتسب عادات العمل المنظم", "Gains organised work habits"),
    ];

    private static readonly (string Ar, string En) Condition = ("أثناء أنشطة اليوم الدراسي", "During the activities of the school day");
    private static readonly (string Ar, string En) Independently = ("باستقلالية، بدرجة ١٠ من ١٠", "Independently, at 10 out of 10");

    /// <summary>The skill items that are a number: their names say what is counted, not what the student does. Performance and
    /// criterion.</summary>
    private static readonly Dictionary<string, ((string Ar, string En) Performance, (string Ar, string En) Criterion)> Quantities = new()
    {
        ["EVS-EPIS"] = (("يقلل نوبات السلوك المستهدف", "Reduces episodes of the target behaviour"), ("بما لا يزيد على مرة واحدة في اليوم", "No more than once a day")),
        ["EVS-WPM"] = (("يقرأ كلمات نص مناسب لمستواه قراءة صحيحة", "Reads the words of a text at own level correctly"), ("بمعدل ٦٠ كلمة في الدقيقة أو أكثر", "At 60 words per minute or more")),
        ["EVS-INTEL"] = (("يتكلم بوضوح يفهمه غير المألوفين", "Speaks clearly enough for unfamiliar listeners"), ("بنسبة ٨٠٪ أو أكثر من كلامه", "In 80% of speech or more")),
    };

    /// <summary>A goal of the Academic domain waits for its subject: without the Education starter seed it is left out, with
    /// its objectives, and created on the first start that finds the subject.</summary>
    public static async Task<IReadOnlyList<SeedDefinition>> ItemsAsync(IDefinitionDirectory directory, CancellationToken ct)
    {
        Dictionary<string, Guid> subjects = [];
        foreach (string code in Subjects.Values.Distinct())
        {
            if (await directory.FindAsync(C.EducationSubject, code, ct) is { } subject)
            {
                subjects[code] = subject.Id;
            }
        }

        var areas = SkillCatalogSeed.Items.Where(i => i.Type == C.SkillArea).ToDictionary(a => a.Code);
        return
        [
            .. Goals.Where(g => !Subjects.TryGetValue(g.Area, out string? subject) || subjects.ContainsKey(subject)).Select(g =>
                new SeedDefinition(C.Goal, GoalCode(g.Area), g.Ar, g.En)
                {
                    Parent = areas[g.Area].Parent, ParentType = C.Domain,
                    Attributes = Subjects.TryGetValue(g.Area, out string? subject) ? new JsonObject { ["subject"] = subjects[subject].ToString() } : null,
                }),
            .. SkillCatalogSeed.Items.Where(i => i.Type == C.SkillItem).Select(Objective),
        ];
    }

    private static SeedDefinition Objective(SeedDefinition item)
    {
        bool quantity = Quantities.TryGetValue(item.Code, out ((string Ar, string En) Performance, (string Ar, string En) Criterion) written);
        (string ar, string en) = quantity ? written.Performance : (item.NameAr, item.NameEn);
        JsonObject attributes = new()
        {
            ["condition"] = Localized(Condition),
            ["criterion"] = Localized(quantity ? written.Criterion : Independently),
            ["measurementType"] = quantity ? C.QuantityType : C.RatingType,
        };
        if (!quantity)
        {
            attributes["target"] = C.HighestRating;
        }

        return new(C.Objective, item.Code.Replace("EVS-", "OBJ-", StringComparison.Ordinal), ar, en)
        {
            Parent = GoalCode(item.Parent!), ParentType = C.Goal, Attributes = attributes,
            Links = new Dictionary<string, IReadOnlyList<string>> { [C.SkillItemLinks] = [item.Code] },
            RequiresLinks = true,
        };
    }

    private static string GoalCode(string area) => area.Replace("EVA-", "GOAL-", StringComparison.Ordinal);

    private static JsonObject Localized((string Ar, string En) text) => new() { ["ar"] = text.Ar, ["en"] = text.En };
}
