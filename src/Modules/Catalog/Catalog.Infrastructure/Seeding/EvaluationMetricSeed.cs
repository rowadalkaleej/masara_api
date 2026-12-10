using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>
/// The starter evaluation metrics of the Diagnosis plan (plans/diagnosis/metrics.md): the headings the school's
/// IEP sheet uses become skill categories (<c>EVH-…</c>) and the observable metrics under them become skills
/// (<c>EV-…</c>). The Diagnosis module links them to diagnoses by code. Seeded unreviewed, with the other starter
/// definitions, when <c>Seed:CatalogStarter</c> is true; specialists review and edit them.
/// </summary>
internal static class EvaluationMetricSeed
{
    /// <summary>Headings: code, domain, Arabic, English.</summary>
    public static readonly (string Code, string Domain, string Ar, string En)[] Headings =
    [
        ("EVH-BEHAV", "BEH", "السلوك", "Behaviour"),
        ("EVH-INTER", "SOC", "التفاعل", "Interaction"),
        ("EVH-ATTN", "COG", "الانتباه", "Attention"),
        ("EVH-VPER", "COG", "الإدراك البصري", "Visual perception"),
        ("EVH-VCOM", "EL", "التواصل اللفظي", "Verbal communication"),
        ("EVH-SELF", "ADP", "مساعدة الذات", "Self-help"),
        ("EVH-ORAL", "EL", "أعضاء النطق", "Oral-motor"),
        ("EVH-ARTIC", "EL", "مخارج الحروف", "Articulation"),
        ("EVH-IMIT", "SOC", "التقليد", "Imitation"),
        ("EVH-RECL", "RL", "اللغة الاستقبالية", "Receptive language"),
        ("EVH-EXPL", "EL", "اللغة التعبيرية", "Expressive language"),
        ("EVH-GMOT", "GM", "المهارات الحركية الكبيرة", "Gross motor"),
        ("EVH-FMOT", "FM", "المهارات الحركية الدقيقة", "Fine motor"),
        ("EVH-BAL", "GM", "التوازن", "Balance"),
        ("EVH-SENS", "SNS", "المعالجة الحسية", "Sensory"),
        ("EVH-PERC", "COG", "الإدراك والتركيز", "Perception and focus"),
        ("EVH-EYE", "SOC", "التواصل البصري", "Eye contact"),
        ("EVH-POST", "GM", "القوام", "Posture and body"),
        ("EVH-WALK", "GM", "المشي والتنقل", "Walking and mobility"),
        ("EVH-READ", "ACD", "القراءة", "Reading"),
        ("EVH-WRIT", "ACD", "الكتابة", "Writing"),
        ("EVH-MATH", "ACD", "الرياضيات", "Mathematics"),
        ("EVH-ENG", "ACD", "اللغة الإنجليزية", "English"),
        ("EVH-SOCS", "SOC", "المهارات الاجتماعية", "Social skills"),
        ("EVH-FCOM", "FC", "التواصل الوظيفي", "Functional communication"),
        ("EVH-EMOR", "EMO", "التنظيم الانفعالي", "Emotional regulation"),
        ("EVH-COGN", "COG", "المفاهيم المعرفية", "Cognitive concepts"),
        ("EVH-DLS", "ADP", "مهارات الحياة اليومية", "Daily living"),
        ("EVH-WORK", "VOC", "عادات العمل", "Work habits"),
        ("EVH-HEAR", "SNS", "المهارات السمعية", "Listening skills"),
        ("EVH-VISN", "SNS", "المهارات البصرية واللمسية", "Vision and touch skills"),
    ];

    /// <summary>Metrics: code, heading, Arabic, English (written as observable behaviours).</summary>
    public static readonly (string Code, string Heading, string Ar, string En)[] Metrics =
    [
        // Shared core.
        ("EV-NAME", "EVH-RECL", "يستجيب لاسمه", "Responds to own name"),
        ("EV-INS1", "EVH-RECL", "ينفذ تعليمات من خطوة واحدة", "Follows a one-step instruction"),
        ("EV-NEEDS", "EVH-VCOM", "يعبّر عن احتياجاته الأساسية", "Expresses basic needs"),
        ("EV-EYE", "EVH-EYE", "يحافظ على التواصل البصري أثناء التفاعل", "Keeps eye contact during interaction"),
        ("EV-SEAT", "EVH-BEHAV", "يبقى في مقعده أثناء النشاط (١٠ دقائق)", "Stays seated during an activity (10 minutes)"),
        ("EV-TOIL", "EVH-SELF", "يستخدم دورة المياه باستقلالية", "Uses the toilet independently"),
        ("EV-FEED", "EVH-SELF", "يأكل بمفرده", "Feeds self"),
        ("EV-PENC", "EVH-FMOT", "يمسك القلم بطريقة صحيحة", "Holds a pencil correctly"),
        ("EV-STAIR", "EVH-GMOT", "يصعد الدرج ويهبطه", "Goes up and down stairs"),

        // Autism.
        ("EV-INIT", "EVH-INTER", "يبادر بالتفاعل مع الآخرين", "Starts interaction with others"),
        ("EV-JATT", "EVH-SOCS", "يشارك في الانتباه المشترك (ينظر لما يُشار إليه)", "Shows joint attention (looks where pointed)"),
        ("EV-TURN", "EVH-SOCS", "ينتظر دوره في لعبة", "Waits for turn in a game"),
        ("EV-REQ", "EVH-FCOM", "يطلب ما يريده بالكلمة أو الصورة أو الإشارة", "Requests a wanted item with a word, picture or sign"),
        ("EV-ANSQ", "EVH-VCOM", "يرد على سؤال بسيط (ما هذا؟)", "Answers a simple question (\"what is this?\")"),
        ("EV-CHNG", "EVH-BEHAV", "يتقبل التغيير في الروتين", "Accepts a change in routine"),
        ("EV-REP", "EVH-BEHAV", "يُكمل النشاط دون أن تعيقه السلوكيات النمطية", "Completes an activity without repetitive behaviour getting in the way"),
        ("EV-SNDT", "EVH-SENS", "يتحمل الأصوات والملمس في الفصل", "Tolerates classroom sounds and textures"),
        ("EV-CALM", "EVH-EMOR", "يهدأ بعد الانزعاج خلال ٥ دقائق", "Calms down within 5 minutes after upset"),
        ("EV-MTCH", "EVH-VPER", "يطابق الصور المتشابهة", "Matches identical pictures"),

        // Intellectual disability and global developmental delay.
        ("EV-CLR", "EVH-COGN", "يميز الألوان الأساسية", "Identifies basic colours"),
        ("EV-SORT", "EVH-PERC", "يصنف الأشياء حسب الفئة", "Sorts objects by category"),
        ("EV-CNT10", "EVH-MATH", "يعد حتى ١٠", "Counts to 10"),
        ("EV-NAMEL", "EVH-READ", "يتعرف على حروف اسمه", "Recognises the letters of own name"),
        ("EV-DRESS", "EVH-SELF", "يلبس ملابسه ويخلعها", "Dresses and undresses"),
        ("EV-WASH", "EVH-DLS", "يغسل يديه", "Washes hands"),
        ("EV-SAFE", "EVH-DLS", "يتعرف على علامات الأمان (خطر، توقف)", "Recognises safety signs (danger, stop)"),
        ("EV-GREET", "EVH-SOCS", "يحيّي الآخرين", "Greets others"),
        ("EV-TASK3", "EVH-WORK", "يكمل مهمة من ثلاث خطوات", "Completes a three-step task"),

        // Learning disabilities.
        ("EV-LSND", "EVH-READ", "يميز أصوات الحروف", "Identifies letter sounds"),
        ("EV-RDWD", "EVH-READ", "يقرأ كلمات الصف بدقة", "Reads grade-level words accurately"),
        ("EV-RRATE", "EVH-READ", "سرعة القراءة (كلمة في الدقيقة)", "Reading rate (words per minute)"),
        ("EV-RCOMP", "EVH-READ", "يفهم المقروء ويجيب عن أسئلته", "Understands a read passage and answers questions"),
        ("EV-SPELL", "EVH-WRIT", "يكتب الكلمات إملائياً بشكل صحيح", "Spells words correctly"),
        ("EV-ORGW", "EVH-WRIT", "يرتب الأفكار في جملة مكتوبة", "Organises ideas in a written sentence"),
        ("EV-PLACE", "EVH-MATH", "يفهم القيمة المكانية", "Understands place value"),
        ("EV-FACTS", "EVH-MATH", "يحفظ حقائق الجمع والطرح", "Recalls addition and subtraction facts"),
        ("EV-WORDP", "EVH-MATH", "يحل مسألة لفظية", "Solves a word problem"),

        // ADHD.
        ("EV-ONTSK", "EVH-ATTN", "يركز على المهمة ١٠ دقائق", "Stays on task for 10 minutes"),
        ("EV-NOINT", "EVH-BEHAV", "ينتظر دوره دون مقاطعة", "Waits without interrupting"),
        ("EV-FINSH", "EVH-ATTN", "يكمل المهمة حتى النهاية", "Finishes a task"),
        ("EV-ORGM", "EVH-WORK", "ينظم أدواته وواجباته", "Organises materials and homework"),
        ("EV-INS2", "EVH-ATTN", "يتذكر تعليمات من خطوتين", "Remembers a two-step instruction"),
        ("EV-IMPUL", "EVH-EMOR", "يتحكم في اندفاعه في اللعب", "Controls impulses in play"),

        // Communication disorders.
        ("EV-PNTP", "EVH-RECL", "يشير إلى الصورة المسماة", "Points to a named picture"),
        ("EV-WHQ", "EVH-RECL", "يفهم أسئلة من؟ ماذا؟ أين؟", "Understands who, what, where questions"),
        ("EV-SENT3", "EVH-EXPL", "يستخدم جملاً من ٣ كلمات", "Uses three-word sentences"),
        ("EV-TSND", "EVH-ARTIC", "ينطق الأصوات المستهدفة في الكلمة", "Produces target sounds in words"),
        ("EV-INTEL", "EVH-ARTIC", "وضوح الكلام لغير المألوفين (%)", "Speech intelligibility to unfamiliar listeners (%)"),
        ("EV-FLU", "EVH-EXPL", "يتكلم بطلاقة دون تأتأة في المحادثة", "Speaks fluently in conversation"),
        ("EV-CTURN", "EVH-EXPL", "يلتزم بالدور في المحادثة", "Takes turns in conversation"),

        // Hearing impairment.
        ("EV-DETS", "EVH-HEAR", "يكتشف وجود الصوت", "Detects sound"),
        ("EV-DISS", "EVH-HEAR", "يميز بين صوتين مختلفين", "Discriminates between two sounds"),
        ("EV-AUDW", "EVH-HEAR", "يتعرف على كلمات مألوفة بالسمع فقط", "Identifies familiar words by listening only"),
        ("EV-SIGN", "EVH-FCOM", "يستخدم لغة الإشارة للتواصل", "Uses sign language to communicate"),
        ("EV-LIP", "EVH-FCOM", "يقرأ الشفاه", "Lip-reads"),
        ("EV-AID", "EVH-DLS", "يعتني بالسماعة أو القوقعة", "Cares for hearing aid or implant"),

        // Visual impairment.
        ("EV-TRACK", "EVH-EYE", "يتتبع الأشياء بصرياً", "Tracks objects visually"),
        ("EV-BRL", "EVH-VISN", "يقرأ بالخط المكبر أو برايل", "Reads large print or Braille"),
        ("EV-TOUCH", "EVH-VISN", "يتعرف على الأشياء باللمس", "Identifies objects by touch"),
        ("EV-OM", "EVH-WALK", "يتنقل في المدرسة باستقلالية (التوجه والحركة)", "Moves around the school independently (orientation and mobility)"),
        ("EV-CANE", "EVH-WALK", "يستخدم العصا البيضاء", "Uses the white cane"),

        // Physical disabilities and cerebral palsy.
        ("EV-SIT", "EVH-POST", "يجلس دون دعم", "Sits without support"),
        ("EV-XFER", "EVH-WALK", "ينتقل من الكرسي وإليه", "Transfers to and from a chair"),
        ("EV-WALK10", "EVH-WALK", "يمشي مسافة ١٠ أمتار", "Walks 10 metres"),
        ("EV-SMALL", "EVH-FMOT", "يلتقط الأشياء الصغيرة", "Picks up small objects"),
        ("EV-SCIS", "EVH-FMOT", "يستخدم المقص", "Uses scissors"),
        ("EV-ADTOOL", "EVH-SELF", "يستخدم أداة الأكل المعدلة", "Uses an adapted eating tool"),

        // Emotional and behavioural disorders.
        ("EV-RULES", "EVH-BEHAV", "يلتزم بقواعد الفصل", "Follows class rules"),
        ("EV-EPIS", "EVH-BEHAV", "عدد نوبات السلوك المستهدف في اليوم", "Target behaviour episodes per day (baseline)"),
        ("EV-FEEL", "EVH-EMOR", "يعبّر عن مشاعره بالكلام", "Expresses feelings in words"),
        ("EV-CORR", "EVH-EMOR", "يتقبل التصحيح دون انفعال", "Accepts correction without outburst"),
        ("EV-COOP", "EVH-SOCS", "يتعاون مع زملائه في نشاط", "Cooperates with peers in an activity"),

        // New items from the school's IEP sheet (breakdown E11).
        ("EV-CALMS", "EVH-BEHAV", "يبقى هادئاً وفي مكانه أثناء النشاط", "Stays calm and seated during an activity"),
        ("EV-JOIN", "EVH-BEHAV", "يشارك الآخرين في النشاط", "Joins others in activities"),
        ("EV-ANGER", "EVH-BEHAV", "يتعامل مع الغضب دون إيذاء الآخرين", "Handles anger without hurting others"),
        ("EV-SPEC", "EVH-INTER", "يستجيب عندما يبادر الأخصائي بالتفاعل", "Responds when the specialist starts interaction"),
        ("EV-REFOC", "EVH-ATTN", "يعود إلى المهمة بعد التشتت", "Returns to the task after a distraction"),
        ("EV-SHAPE", "EVH-VPER", "يجد شكلاً بين أشكال أخرى", "Finds a shape among others"),
        ("EV-COPYD", "EVH-VPER", "ينسخ رسماً بسيطاً", "Copies a simple drawing"),
        ("EV-ORALX", "EVH-ORAL", "لا يحتاج إلى تدريبات أعضاء النطق", "Does not need oral-motor exercises"),
        ("EV-LIPS", "EVH-ORAL", "يقلد حركات الشفاه واللسان", "Imitates lip and tongue movements"),
        ("EV-IMACT", "EVH-IMIT", "يقلد حركة", "Imitates an action"),
        ("EV-IMSND", "EVH-IMIT", "يقلد صوتاً أو كلمة", "Imitates a sound or word"),
        ("EV-NAMEO", "EVH-EXPL", "يسمي الأشياء المألوفة", "Names common objects"),
        ("EV-JUMP", "EVH-GMOT", "يقفز بالقدمين معاً", "Jumps with both feet"),
        ("EV-BALL", "EVH-GMOT", "يرمي الكرة ويلتقطها", "Throws and catches a ball"),
        ("EV-FOOT1", "EVH-BAL", "يقف على قدم واحدة ٥ ثوانٍ", "Stands on one foot for 5 seconds"),
        ("EV-LINE", "EVH-BAL", "يمشي على خط مستقيم", "Walks along a line"),
        ("EV-SENSIN", "EVH-SENS", "يتحمل المثيرات الحسية في الفصل", "Tolerates sensory input in class"),
        ("EV-PUZZ", "EVH-PERC", "يكمل لغزاً بسيطاً (بزل)", "Completes a simple puzzle"),
        ("EV-DEFRM", "EVH-POST", "سلامة القوام من التشوهات", "Body posture free of deformities"),
        ("EV-RUN", "EVH-WALK", "يجري دون أن يسقط", "Runs without falling"),
        ("EV-WLTR", "EVH-WRIT", "يكتب الحروف بشكل صحيح", "Writes letters correctly"),
        ("EV-ENLTR", "EVH-ENG", "يتعرف على الحروف الإنجليزية", "Recognises English letters"),
        ("EV-ENWD", "EVH-ENG", "يقرأ كلمات إنجليزية بسيطة", "Reads simple English words"),
        ("EV-ENQ", "EVH-ENG", "يجيب عن سؤال بسيط بالإنجليزية", "Answers a simple question in English"),
    ];

    public static void AddTo(List<SeedDefinition> items)
    {
        foreach ((string code, string domain, string ar, string en) in Headings)
        {
            items.Add(new(C.SkillCategory, code, ar, en) { Parent = domain, ParentType = C.Domain });
        }

        foreach ((string code, string heading, string ar, string en) in Metrics)
        {
            items.Add(new(C.Skill, code, ar, en)
            {
                Parent = heading,
                ParentType = C.SkillCategory,
                Attributes = new JsonObject { ["observableBehavior"] = new JsonObject { ["ar"] = ar, ["en"] = en } },
            });
        }
    }
}
