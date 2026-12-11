using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// The standard evaluation items of the Diagnosis module (plans/diagnosis/revision-2.md, C4): skill areas
/// (<c>EVA-…</c>) under the Catalog's developmental domains, and observable items (<c>EVS-…</c>) under them, written
/// as what the student does. The Diagnosis module links them to the shared core and to diagnoses by code and rates
/// them on its own 0–10 rating. Seeded unreviewed, with the other starter definitions, when
/// <c>Seed:CatalogStarter</c> is true; specialists review and edit them.
/// </summary>
internal static class EvaluationMetricSeed
{
    /// <summary>Skill areas: code, domain, Arabic, English.</summary>
    public static readonly (string Code, string Domain, string Ar, string En)[] Areas =
    [
        ("EVA-COG-CON", "COG", "المفاهيم والتفكير", "Concepts and thinking"),
        ("EVA-COG-ATT", "COG", "الانتباه والذاكرة", "Attention and memory"),
        ("EVA-RL-UND", "RL", "فهم اللغة", "Understanding language"),
        ("EVA-EL-LANG", "EL", "المفردات والجمل", "Words and sentences"),
        ("EVA-EL-SPCH", "EL", "النطق والطلاقة", "Speech sounds and fluency"),
        ("EVA-FC-USE", "FC", "التواصل اليومي", "Everyday communication"),
        ("EVA-SOC-INT", "SOC", "التفاعل", "Interaction"),
        ("EVA-SOC-PLAY", "SOC", "اللعب والتقليد", "Play and imitation"),
        ("EVA-EMO-REG", "EMO", "المشاعر وضبط النفس", "Feelings and self-control"),
        ("EVA-BEH-CLS", "BEH", "السلوك الصفي", "Classroom behaviour"),
        ("EVA-FM-HAND", "FM", "مهارات اليد", "Hand skills"),
        ("EVA-FM-PRE", "FM", "مهارات ما قبل الكتابة", "Pre-writing"),
        ("EVA-GM-MOB", "GM", "التنقل", "Mobility"),
        ("EVA-GM-BAL", "GM", "التوازن والقوام", "Balance and posture"),
        ("EVA-GM-BALL", "GM", "مهارات الكرة", "Ball skills"),
        ("EVA-ADP-SELF", "ADP", "العناية بالذات", "Self-care"),
        ("EVA-ADP-SAFE", "ADP", "السلامة", "Safety"),
        ("EVA-SNS-RESP", "SNS", "الاستجابة الحسية", "Sensory responses"),
        ("EVA-SNS-VIS", "SNS", "البصر واللمس", "Seeing and touch"),
        ("EVA-SNS-HEAR", "SNS", "السمع", "Listening"),
        ("EVA-ACD-READ", "ACD", "القراءة", "Reading"),
        ("EVA-ACD-WRIT", "ACD", "الكتابة", "Writing"),
        ("EVA-ACD-MATH", "ACD", "الرياضيات", "Mathematics"),
        ("EVA-VOC-WORK", "VOC", "عادات العمل", "Work habits"),
    ];

    /// <summary>Items: code, skill area, Arabic, English.</summary>
    public static readonly (string Code, string Area, string Ar, string En)[] Items =
    [
        // Standard core (revision-2.md C4, approved 2026-12-11).
        ("EVS-MATCH", "EVA-COG-CON", "يطابق الأشياء والصور المتماثلة", "Matches identical objects and pictures"),
        ("EVS-SORT", "EVA-COG-CON", "يصنّف الأشياء حسب اللون أو الشكل أو الحجم", "Sorts objects by colour, shape or size"),
        ("EVS-ATTN5", "EVA-COG-ATT", "يركّز على نشاط يقوده الكبار مدة ٥ دقائق", "Keeps attention on an adult-led task for 5 minutes"),
        ("EVS-RECALL3", "EVA-COG-ATT", "يتذكر ثلاثة أشياء بعد إخفائها", "Recalls three objects after they are hidden"),
        ("EVS-PUZZ4", "EVA-COG-CON", "يُكمل لغزاً من ٤ قطع", "Completes a 4-piece puzzle"),
        ("EVS-NAME", "EVA-RL-UND", "يستجيب لاسمه", "Responds to own name"),
        ("EVS-INS1", "EVA-RL-UND", "ينفذ تعليمات من خطوة واحدة", "Follows a one-step instruction"),
        ("EVS-INS2", "EVA-RL-UND", "ينفذ تعليمات من خطوتين", "Follows a two-step instruction"),
        ("EVS-POINT", "EVA-RL-UND", "يشير إلى الأشياء المألوفة عند تسميتها", "Points to common objects when named"),
        ("EVS-WHQ", "EVA-RL-UND", "يجيب عن أسئلة من/ماذا/أين البسيطة", "Answers simple who/what/where questions"),
        ("EVS-NAMEO", "EVA-EL-LANG", "يسمّي الأشياء والصور المألوفة", "Names common objects and pictures"),
        ("EVS-SENT3", "EVA-EL-LANG", "يستخدم جملاً من ثلاث كلمات أو أكثر", "Uses sentences of three words or more"),
        ("EVS-SOUNDS", "EVA-EL-SPCH", "ينطق الأصوات المتوقعة لعمره بوضوح", "Produces age-expected speech sounds clearly"),
        ("EVS-DESC", "EVA-EL-LANG", "يصف صورة أو حدثاً", "Describes a picture or an event"),
        ("EVS-REQ", "EVA-FC-USE", "يطلب ما يريد (بالكلام أو الإشارة أو الصور)", "Requests wanted items (words, signs or pictures)"),
        ("EVS-NEEDS", "EVA-FC-USE", "يعبّر عن احتياجاته الأساسية", "Expresses basic needs (hungry, toilet, pain)"),
        ("EVS-REFUSE", "EVA-FC-USE", "يرفض أو يعترض بطريقة مقبولة", "Refuses or protests appropriately"),
        ("EVS-EYE", "EVA-SOC-INT", "يحافظ على التواصل البصري أثناء التفاعل", "Keeps eye contact during interaction"),
        ("EVS-TURN", "EVA-SOC-PLAY", "ينتظر دوره في اللعب", "Takes turns in a game"),
        ("EVS-JOIN", "EVA-SOC-PLAY", "يشارك أقرانه في نشاط جماعي", "Joins peers in a shared activity"),
        ("EVS-GREET", "EVA-SOC-INT", "يحيّي الأشخاص المألوفين", "Greets familiar people"),
        ("EVS-IMIT", "EVA-SOC-PLAY", "يقلّد حركات الكبار", "Imitates an adult's actions"),
        ("EVS-FEEL", "EVA-EMO-REG", "يسمّي المشاعر الأساسية", "Names basic feelings (happy, sad, angry)"),
        ("EVS-CALM", "EVA-EMO-REG", "يهدأ خلال ٥ دقائق بمساعدة", "Calms down within 5 minutes with support"),
        ("EVS-CHANGE", "EVA-EMO-REG", "يتقبّل التغيير في الروتين", "Accepts a change in routine"),
        ("EVS-SEAT", "EVA-BEH-CLS", "يبقى في مقعده أثناء النشاط (١٠ دقائق)", "Stays seated during an activity (10 minutes)"),
        ("EVS-RULES", "EVA-BEH-CLS", "يلتزم بقواعد الفصل", "Follows class rules"),
        ("EVS-WAIT", "EVA-BEH-CLS", "ينتظر دون مقاطعة", "Waits without interrupting"),
        ("EVS-EPIS", "EVA-BEH-CLS", "عدد نوبات السلوك المستهدف في اليوم", "Target behaviour episodes per day"),
        ("EVS-GRASP", "EVA-FM-PRE", "يمسك القلم بمسكة وظيفية", "Holds a pencil with a functional grasp"),
        ("EVS-COPY", "EVA-FM-PRE", "ينسخ خطاً ودائرة وعلامة +", "Copies a line, a circle and a cross"),
        ("EVS-CUT", "EVA-FM-HAND", "يقص على خط مستقيم بالمقص", "Cuts along a straight line with scissors"),
        ("EVS-SMALL", "EVA-FM-HAND", "يلتقط الأشياء الصغيرة ويضعها", "Picks up and places small objects"),
        ("EVS-WALK10", "EVA-GM-MOB", "يمشي ١٠ أمتار دون مساعدة", "Walks 10 metres without support"),
        ("EVS-STAIRS", "EVA-GM-MOB", "يصعد الدرج وينزله", "Goes up and down stairs"),
        ("EVS-FOOT1", "EVA-GM-BAL", "يحافظ على توازنه على قدم واحدة ٣ ثوانٍ", "Keeps balance on one foot for 3 seconds"),
        ("EVS-BALL", "EVA-GM-BALL", "يرمي كرة كبيرة ويلتقطها", "Throws and catches a large ball"),
        ("EVS-POSTURE", "EVA-GM-BAL", "يحافظ على جلسة معتدلة أثناء النشاط", "Keeps an upright sitting posture during a task"),
        ("EVS-TOILET", "EVA-ADP-SELF", "يستخدم دورة المياه باستقلالية", "Uses the toilet independently"),
        ("EVS-FEED", "EVA-ADP-SELF", "يأكل ويشرب بمفرده", "Feeds self with a spoon and cup"),
        ("EVS-DRESS", "EVA-ADP-SELF", "يلبس ملابسه ويخلعها", "Dresses and undresses"),
        ("EVS-WASH", "EVA-ADP-SELF", "يغسل يديه ويجففهما", "Washes and dries hands"),
        ("EVS-DANGER", "EVA-ADP-SAFE", "يدرك مصادر الخطر (الطريق، الحرارة، الغرباء)", "Recognises danger (road, heat, strangers)"),
        ("EVS-TOLER", "EVA-SNS-RESP", "يتقبّل الأصوات والملامس اليومية", "Tolerates everyday sounds and textures"),
        ("EVS-TRACK", "EVA-SNS-VIS", "يتتبع شيئاً متحركاً بعينيه", "Tracks a moving object with the eyes"),
        ("EVS-MESSY", "EVA-SNS-RESP", "يشارك في أنشطة اللعب بالرمل والألوان", "Takes part in messy play (sand, paint)"),
        ("EVS-READWD", "EVA-ACD-READ", "يقرأ كلمات مستوى صفه", "Reads grade-level words"),
        ("EVS-RCOMP", "EVA-ACD-READ", "يفهم نصاً قصيراً مقروءاً", "Understands a short read text"),
        ("EVS-WRITE", "EVA-ACD-WRIT", "يكتب الحروف والكلمات بشكل صحيح", "Writes letters and words correctly"),
        ("EVS-NUM20", "EVA-ACD-MATH", "يعد ويتعرف على الأعداد حتى ٢٠", "Counts and recognises numbers to 20"),
        ("EVS-ADD10", "EVA-ACD-MATH", "يجمع ويطرح ضمن ١٠", "Adds and subtracts within 10"),
        ("EVS-WPM", "EVA-ACD-READ", "عدد الكلمات المقروءة صحيحاً في الدقيقة", "Words read correctly per minute"),
        ("EVS-TASK3", "EVA-VOC-WORK", "يُكمل مهمة من ثلاث خطوات حتى النهاية", "Completes a three-step task to the end"),
        ("EVS-ORG", "EVA-VOC-WORK", "ينظم أدواته وأغراضه", "Keeps own materials organised"),

        // Extra items linked to diagnoses (plans/diagnosis/metrics.md, rated on the 0–10 rating).
        ("EVS-INIT", "EVA-SOC-INT", "يبادر بالتفاعل مع الآخرين", "Starts interaction with others"),
        ("EVS-JATT", "EVA-SOC-INT", "ينظر إلى ما يُشار إليه (الانتباه المشترك)", "Looks where an adult points (joint attention)"),
        ("EVS-REP", "EVA-BEH-CLS", "يُكمل النشاط دون أن تعيقه السلوكيات النمطية", "Completes an activity without repetitive behaviour getting in the way"),
        ("EVS-COLOUR", "EVA-COG-CON", "يميز الألوان الأساسية", "Identifies basic colours"),
        ("EVS-OWNNAME", "EVA-ACD-READ", "يتعرف على حروف اسمه", "Recognises the letters of own name"),
        ("EVS-SIGNS", "EVA-ADP-SAFE", "يتعرف على علامات الأمان (خطر، توقف)", "Recognises safety signs (danger, stop)"),
        ("EVS-LSND", "EVA-ACD-READ", "يميز أصوات الحروف", "Identifies letter sounds"),
        ("EVS-SPELL", "EVA-ACD-WRIT", "يكتب الكلمات إملائياً بشكل صحيح", "Spells words correctly"),
        ("EVS-ORGW", "EVA-ACD-WRIT", "يرتب الأفكار في جملة مكتوبة", "Organises ideas in a written sentence"),
        ("EVS-PLACE", "EVA-ACD-MATH", "يفهم القيمة المكانية", "Understands place value"),
        ("EVS-FACTS", "EVA-ACD-MATH", "يتذكر حقائق الجمع والطرح", "Recalls addition and subtraction facts"),
        ("EVS-WORDP", "EVA-ACD-MATH", "يحل مسألة لفظية", "Solves a word problem"),
        ("EVS-ONTASK", "EVA-COG-ATT", "يركز على المهمة ١٠ دقائق", "Stays on task for 10 minutes"),
        ("EVS-FINISH", "EVA-COG-ATT", "يكمل المهمة حتى النهاية", "Finishes a task"),
        ("EVS-IMPULSE", "EVA-EMO-REG", "يتحكم في اندفاعه أثناء اللعب", "Controls impulses in play"),
        ("EVS-FLUENT", "EVA-EL-SPCH", "يتكلم بطلاقة في المحادثة", "Speaks fluently in conversation"),
        ("EVS-INTEL", "EVA-EL-SPCH", "وضوح الكلام لغير المألوفين", "Speech intelligibility to unfamiliar listeners"),
        ("EVS-CTURN", "EVA-EL-LANG", "يلتزم بالدور في المحادثة", "Takes turns in conversation"),
        ("EVS-DETECT", "EVA-SNS-HEAR", "يكتشف وجود الصوت", "Detects sound"),
        ("EVS-DISCRIM", "EVA-SNS-HEAR", "يميز بين صوتين مختلفين", "Tells two different sounds apart"),
        ("EVS-AUDWD", "EVA-SNS-HEAR", "يتعرف على كلمات مألوفة بالسمع فقط", "Identifies familiar words by listening only"),
        ("EVS-SIGNLANG", "EVA-FC-USE", "يستخدم لغة الإشارة للتواصل", "Uses sign language to communicate"),
        ("EVS-LIPREAD", "EVA-FC-USE", "يقرأ الشفاه", "Lip-reads"),
        ("EVS-AIDCARE", "EVA-ADP-SELF", "يعتني بالسماعة أو القوقعة", "Cares for own hearing aid or implant"),
        ("EVS-BRAILLE", "EVA-SNS-VIS", "يقرأ بالخط المكبر أو برايل", "Reads large print or Braille"),
        ("EVS-TOUCHID", "EVA-SNS-VIS", "يتعرف على الأشياء باللمس", "Identifies objects by touch"),
        ("EVS-OM", "EVA-GM-MOB", "يتنقل في المدرسة باستقلالية", "Moves around the school independently"),
        ("EVS-CANE", "EVA-GM-MOB", "يستخدم العصا البيضاء", "Uses the white cane"),
        ("EVS-SIT", "EVA-GM-BAL", "يجلس دون دعم", "Sits without support"),
        ("EVS-TRANSFER", "EVA-GM-MOB", "ينتقل من الكرسي وإليه", "Transfers to and from a chair"),
        ("EVS-ADTOOL", "EVA-ADP-SELF", "يستخدم أداة الأكل المعدلة", "Uses an adapted eating tool"),
        ("EVS-ACCEPTC", "EVA-EMO-REG", "يتقبل التصحيح بهدوء", "Accepts correction calmly"),
        ("EVS-COOP", "EVA-SOC-PLAY", "يتعاون مع زملائه في نشاط", "Cooperates with peers in an activity"),
    ];

    public static void AddTo(List<SeedDefinition> items)
    {
        foreach ((string code, string domain, string ar, string en) in Areas)
        {
            items.Add(new(C.SkillCategory, code, ar, en) { Parent = domain, ParentType = C.Domain });
        }

        foreach ((string code, string area, string ar, string en) in Items)
        {
            items.Add(new(C.Skill, code, ar, en)
            {
                Parent = area,
                ParentType = C.SkillCategory,
                Attributes = new JsonObject { ["observableBehavior"] = new JsonObject { ["ar"] = ar, ["en"] = en } },
            });
        }
    }
}
