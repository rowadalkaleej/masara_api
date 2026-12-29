using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;

namespace Notifications.Infrastructure.Seeding;

/// <summary>The default text of every event (F3, G1), the same on each channel unless the event says otherwise; edited
/// later on the templates screen. Placeholders: {student}, {number}, {grade}, {group}, {branch}, {what}, {code},
/// {minutes}, {title}, {reason}, {date}, {outcome}, {link}, {requested}, {due}, {until}, {count}, {user}, {by}.</summary>
internal static class TemplateSeeder
{
    private sealed record Text(string Key, string TitleAr, string TitleEn, string BodyAr, string BodyEn)
    {
        /// <summary>No template outside the app, so nothing is sent there.</summary>
        public bool InAppOnly { get; init; }

        /// <summary>A different text for the channels outside the app.</summary>
        public Text? Outside { get; init; }
    }

    private static readonly Text[] Defaults =
    [
        new(NotificationTemplateKeys.ParentLinked, "مرحباً بكم في مسارة", "Welcome to Masara",
            "تم تسجيلكم ولي أمر للطالب {student}. يمكنكم الدخول برقم الجوال.", "You were registered as a guardian of {student}. Sign in with your phone number."),
        new(NotificationTemplateKeys.StudentRegistered, "تسجيل الطالب", "Student registered",
            "تم تسجيل الطالب {student} برقم {number}.", "{student} was registered with number {number}."),
        new(NotificationTemplateKeys.StudentEnrolled, "قيد الطالب", "Student enrolled",
            "تم قيد الطالب {student} في {grade} - {group}، {branch}.", "{student} was enrolled in {grade} - {group}, {branch}."),
        new(NotificationTemplateKeys.StudentMoved, "نقل الطالب", "Student moved",
            "تم نقل الطالب {student} إلى {grade} - {group}، {branch}.", "{student} was moved to {grade} - {group}, {branch}."),
        new(NotificationTemplateKeys.StudentWithdrawn, "انسحاب الطالب", "Student withdrawn",
            "تم تسجيل انسحاب الطالب {student}.", "{student} was withdrawn."),
        new(NotificationTemplateKeys.StudentFileChanged, "تحديث ملف الطالب", "Student file updated",
            "تم تحديث ملف الطالب {student}: {what}.", "The file of {student} was updated: {what}."),
        new(NotificationTemplateKeys.StudentIdChanged, "تغيير رقم الهوية", "ID number changed",
            "تم تغيير رقم هوية الطالب {student}، ورقمه الجديد {number}.", "The ID number of {student} was changed; the new student number is {number}."),
        new(NotificationTemplateKeys.TermResultPublished, "نتائج الفصل", "Term results",
            "نتائج {student} متاحة الآن في التطبيق.", "Results of {student} are now available in the app."),
        new(NotificationTemplateKeys.YearResultPublished, "النتيجة النهائية", "Year result",
            "النتيجة النهائية للطالب {student} متاحة الآن في التطبيق.", "The year result of {student} is now available in the app."),
        new(NotificationTemplateKeys.OneTimeCode, "رمز التحقق", "Verification code",
            "رمز التحقق: {code}. صالح لمدة {minutes} دقائق.", "Your code is {code}. It is valid for {minutes} minutes."),
        new(NotificationTemplateKeys.ParentInvited, "حسابكم في مسارة", "Your Masara account",
            "تم إنشاء حساب ولي أمر لكم. ادخلوا برقم هذا الجوال برمز يصلكم برسالة، أو بكلمة المرور بعد تعيينها من الرابط المرسل إلى بريدكم.",
            "A guardian account was created for you. Sign in with this phone number using a code sent by SMS, or with a password after setting it from the link sent to your email."),
        new(NotificationTemplateKeys.ConversationMessagePosted, "رسالة جديدة", "New message",
            "رسالة جديدة بخصوص الطالب {student} في محادثة: {title}.", "There is a new message about {student} in: {title}.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.ConversationMessagePosted, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.ConversationMemberAdded, "إضافتكم إلى محادثة", "Added to a conversation",
            "أضافكم المشرف إلى محادثة بخصوص الطالب {student}: {title}.",
            "A Supervisor added you to a conversation about {student}: {title}.") { InAppOnly = true },
        new(NotificationTemplateKeys.ConversationActivityRequest, "أنشطة للمنزل", "Activities for home",
            "يطلب منكم المشرف القيام بأنشطة في المنزل مع الطالب {student}: {title}.", "A Supervisor asks you to do activities at home with {student}: {title}.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.ConversationActivityRequest, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.ConversationRequestedReportReady, "التقرير المطلوب جاهز", "The requested report is ready",
            "تقرير التقدّم المطلوب عن الطالب {student} جاهز، ورابطه في المحادثة.",
            "The progress report that was requested about {student} is ready. The conversation has a link to it.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.ConversationRequestedReportReady, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.ConversationOverdue, "محادثة متأخرة", "Overdue conversation",
            "محادثة بخصوص الطالب {student} تنتظر ردكم منذ أكثر من مهلة الرد: {title}.",
            "A conversation about {student} has waited for your answer longer than the response time: {title}.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.ConversationOverdue, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.ReferralSubmitted, "إحالة جديدة", "New referral",
            "أُرسلت إحالة للطالب {student} وهي بانتظار قراركم.", "A referral was sent for {student} and waits for your decision.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReferralAccepted, "قبول الإحالة", "Referral accepted",
            "قُبلت إحالتكم للطالب {student}.", "Your referral for {student} was accepted.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReferralDeclined, "رفض الإحالة", "Referral declined",
            "رُفضت إحالتكم للطالب {student}. افتحوا الإحالة لقراءة السبب.", "Your referral for {student} was declined. Open it to read the reason.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReportExpected, "حان موعد التقرير الطبي", "Medical report due",
            "حلّ الموعد المتوقع لتقرير طبي للطالب {student}، ولم يُرفق التقرير بعد.",
            "The expected date of a medical report of {student} has come, and the report is not attached yet.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReportUploaded, "تقرير من ولي الأمر", "Report from a guardian",
            "رفع ولي أمر الطالب {student} تقريراً، وهو بانتظار قبولكم.",
            "A guardian of {student} uploaded a report. It waits for you to accept it.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReportUploadAccepted, "قبول التقرير", "Report accepted",
            "قبلت المدرسة التقرير الذي رفعتموه للطالب {student}.", "The school accepted the report you uploaded for {student}.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.ReportUploadAccepted, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.EducationalDiagnosisStarted, "بدء التشخيص التربوي", "Educational diagnosis started",
            "بدأ التشخيص التربوي للطالب {student}.", "An educational diagnosis has started for {student}.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.EducationalDiagnosisStarted, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.SectionAssigned, "قسم تشخيص بانتظاركم", "A diagnosis section for you",
            "أُسند إليكم قسم من التشخيص التربوي للطالب {student}.", "You were given a section of the educational diagnosis of {student}.") { InAppOnly = true },
        new(NotificationTemplateKeys.SectionReturned, "إعادة قسم التشخيص", "Diagnosis section returned",
            "أُعيد إليكم قسم من التشخيص التربوي للطالب {student}. السبب: {reason}",
            "A section of the educational diagnosis of {student} was returned to you. Reason: {reason}") { InAppOnly = true },
        new(NotificationTemplateKeys.SectionSignedAgain, "توقيع قسم التشخيص من جديد", "Diagnosis section signed again",
            "وُقّع من جديد القسم الذي أعدتموه من التشخيص التربوي للطالب {student}.",
            "The section you returned in the educational diagnosis of {student} is signed again.") { InAppOnly = true },
        new(NotificationTemplateKeys.EducationalDiagnosisSubmitted, "اكتمال أقسام التشخيص", "Diagnosis sections complete",
            "وُقّعت جميع أقسام التشخيص التربوي للطالب {student}.", "Every section of the educational diagnosis of {student} is signed.") { InAppOnly = true },
        new(NotificationTemplateKeys.SectionsToReassign, "أقسام بانتظار الإسناد", "Sections to give to someone else",
            "غادر أحد أعضاء فريق رعاية الطالب {student} وله أقسام تشخيص غير موقّعة. أسندوها إلى غيره.",
            "A member left the care team of {student} with diagnosis sections that are not signed. Give them to someone else.") { InAppOnly = true },
        new(NotificationTemplateKeys.EducationalDiagnosisApproved, "اعتماد التشخيص التربوي", "Educational diagnosis approved",
            "اعتُمد التشخيص التربوي للطالب {student}. افتحوه لقراءته.", "The educational diagnosis of {student} was approved. Open it to read it.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReviewDateReached, "حان موعد المراجعة", "Review date reached",
            "حلّ موعد المراجعة المحدد في التشخيص التربوي للطالب {student}.",
            "The review date set in the educational diagnosis of {student} has come.") { InAppOnly = true },
        new(NotificationTemplateKeys.ReDiagnosisDue, "حان موعد إعادة التشخيص", "Re-diagnosis due",
            "حلّ الموعد المحدد لإعادة تشخيص الطالب {student}.", "The due date of a re-diagnosis of {student} has come.") { InAppOnly = true },
        new(NotificationTemplateKeys.MedicalDiagnosisAdded, "تشخيص طبي بعد الاعتماد", "Medical diagnosis after the approval",
            "أُضيف تشخيص طبي للطالب {student} بعد اعتماد تشخيصه التربوي. يمكنكم بدء إعادة التشخيص.",
            "A medical diagnosis of {student} was added after the educational diagnosis was approved. You can start a re-diagnosis.") { InAppOnly = true },
        new(NotificationTemplateKeys.EducationalDiagnosisToRead, "جديد للاطلاع", "Something new to read",
            "اعتُمد التشخيص التربوي للطالب {student}، ويمكنكم الاطلاع عليه.", "The educational diagnosis of {student} was approved. You can read it now.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.EducationalDiagnosisToRead, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.DiagnosisPartShown, "جديد للاطلاع", "Something new to read",
            "أتاحت لكم المدرسة الاطلاع على معلومات جديدة في ملف الطالب {student}.", "The school has made something new in the file of {student} available to you.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.DiagnosisPartShown, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.QuestionsFromSchool, "أسئلة من المدرسة", "Questions from the school",
            "لديكم أسئلة من المدرسة عن {student}. الإجابة عنها اختيارية.", "The school has questions for you about {student}. Answering them is optional.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.QuestionsFromSchool, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.OwnTextWaiting, "نص خاص بانتظار قراركم", "Own text waits for your decision",
            "اعتُمد هدف كتبه فريق الرعاية بكلماته، وهو بانتظار قراركم بضمّه إلى الدليل.",
            "An objective a care team wrote in its own words was approved and waits for your decision to join the catalog.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepDraftCreated, "مسودة خطة فردية جديدة", "New Draft IEP",
            "أُنشئت مسودة خطة تربوية فردية جديدة للطالب {student}. افتحوها لاستكمالها.",
            "There is a new Draft IEP of {student}. Open it to finish it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepEdited, "تعديل على الخطة الفردية", "IEP changed",
            "عُدّلت الخطة التربوية الفردية للطالب {student}. يعرض سجل الخطة ما تغيّر.",
            "The IEP of {student} was changed. Its history shows what changed.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepActivationNear, "موعد تفعيل الخطة الفردية يقترب", "Draft IEP to activate soon",
            "ينبغي تفعيل مسودة الخطة التربوية الفردية للطالب {student} قبل نهاية يوم {date}.",
            "The Draft IEP of {student} should be active by {date}.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepObjectivesToReassign, "أهداف بحاجة إلى مسؤول جديد", "Objectives to reassign",
            "غادر فريقَ الرعاية شخصٌ مسؤول عن أهداف في الخطة التربوية الفردية للطالب {student}. أسندوها إلى غيره.",
            "Someone who is responsible for objectives in the IEP of {student} left the care team. Give the objectives to somebody else.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepPendingObjectiveSent, "هدف بانتظار موافقتكم", "Pending objective to approve",
            "كُتب هدف بصياغة خاصة في الخطة التربوية الفردية للطالب {student}، وهو بانتظار موافقتكم.",
            "An objective in own words was written in the IEP of {student}. It waits for your approval.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepPendingObjectiveRejected, "رفض هدف كتبتموه", "Pending objective rejected",
            "رُفض الهدف الذي كتبتموه في الخطة التربوية الفردية للطالب {student}. السبب: {reason}",
            "The objective you wrote in the IEP of {student} was rejected. Reason: {reason}") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSuggestionWaiting, "اقتراح للخطة الفردية بانتظار قراركم", "A suggestion for an IEP waits for your decision",
            "قُدّم اقتراح للخطة التربوية الفردية للطالب {student}. افتحوا الخطة لاعتماده أو رفضه.",
            "Something was suggested for the IEP of {student}. Open the IEP to approve or reject it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionChangeProposed, "تعديل على جلسة بانتظار قراركم", "A change of a session waits for your decision",
            "اقتُرح تعديل على جلسة مكتملة في الخطة التربوية الفردية للطالب {student}. تبقى القيم السابقة معتمدة إلى أن تقبلوه أو ترفضوه.",
            "A change of a Complete session was proposed in the IEP of {student}. The earlier values count until you accept or reject it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionChangeAccepted, "قبول تعديل اقترحتموه على جلسة", "Your change of a session was accepted",
            "قُبل التعديل الذي اقترحتموه على جلسة في الخطة التربوية الفردية للطالب {student}.",
            "The change of a session that you proposed in the IEP of {student} was accepted.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionChangeRejected, "رفض تعديل اقترحتموه على جلسة", "Your change of a session was rejected",
            "رُفض التعديل الذي اقترحتموه على جلسة في الخطة التربوية الفردية للطالب {student}. السبب: {reason}",
            "The change of a session that you proposed in the IEP of {student} was rejected. Reason: {reason}") { InAppOnly = true },
        new(NotificationTemplateKeys.IepFileRemovalProposed, "اقتراح حذف ملف من جلسة بانتظار قراركم", "Removing a file of a session waits for your decision",
            "اقتُرح حذف ملف من جلسة موقّعة في الخطة التربوية الفردية للطالب {student}. يبقى الملف إلى أن تقبلوا الحذف أو ترفضوه.",
            "It was proposed to remove a file of a signed session in the IEP of {student}. The file stays until you accept or reject it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepFileRemovalAccepted, "قبول حذف ملف من جلسة", "The file of a session was removed",
            "قُبل حذف الملف الذي اقترحتم حذفه من جلسة في الخطة التربوية الفردية للطالب {student}. أُخفي الملف من الجلسة، ويبقى محفوظًا في سجلها.",
            "Your proposal to remove a file of a session in the IEP of {student} was accepted. The file is hidden from the session and kept in its history.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepFileRemovalRejected, "رفض حذف ملف من جلسة", "The file of a session stays",
            "رُفض حذف الملف الذي اقترحتم حذفه من جلسة في الخطة التربوية الفردية للطالب {student}، وبقي الملف. السبب: {reason}",
            "Your proposal to remove a file of a session in the IEP of {student} was rejected. The file stays. Reason: {reason}") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionFileToSee, "ملف جديد من جلسات طفلكم", "A new file from a session of your child",
            "أتاحت لكم المدرسة ملفًا من جلسات الطالب {student}. يمكنكم الاطلاع عليه الآن.",
            "The school shows you a file from a session of {student}. You can see it now.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.IepSessionFileToSee, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.IepRuleMet, "هدف حقّق قاعدة الإتقان", "The mastery rule of an objective is met",
            "تحقّقت قاعدة الإتقان لأحد أهداف الخطة التربوية الفردية للطالب {student}. يبقى الهدف بانتظار تأكيد المشرف.",
            "The mastery rule of an objective in the IEP of {student} is met. The objective waits for a Supervisor to confirm it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionLeftOpen, "جلسة بقيت مفتوحة مدة طويلة", "A session was left open too long",
            "بدأت جلسة الطالب {student} مع {teacher}، ومضى ضعف مدتها المخططة دون أن تُحفظ. لم تعد تُحسب جلسة جارية، ويبقى ما سُجّل فيها. افتحوا الجلسة لحفظها أو توقيعها.",
            "The session of {student} with {teacher} was started and not saved for twice its planned length. It no longer counts as running, and what was recorded stays. Open it to save or sign it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepRuleNoLongerMet, "قاعدة الإتقان لم تعد محقّقة", "The rule is no longer met",
            "لم تعد قاعدة الإتقان محقّقة لأحد الأهداف المتقنة في الخطة التربوية الفردية للطالب {student}. يبقى الهدف متقنًا ما لم تعيدوا فتحه.",
            "The mastery rule of a Mastered objective in the IEP of {student} is no longer met. The objective stays Mastered unless you reopen it.")
            { InAppOnly = true },
        new(NotificationTemplateKeys.IepCheckNotReached, "فحص المتابعة لم يبلغ المستهدف", "A follow-up check did not reach the target",
            "لم تبلغ نتيجة فحص المتابعة المستهدف لأحد الأهداف المتقنة في الخطة التربوية الفردية للطالب {student}. يبقى الهدف متقنًا ما لم تعيدوا فتحه.",
            "The follow-up check of a Mastered objective in the IEP of {student} did not reach the target. The objective stays Mastered unless you reopen it.")
            { InAppOnly = true },
        new(NotificationTemplateKeys.IepNoImprovement, "هدف يحتاج إلى مراجعة: نتائجه لا تتحسّن", "An objective needs review: its results are not improving",
            "النتائج الأخيرة لأحد أهداف الخطة التربوية الفردية للطالب {student} ليست أفضل مما سبقها. افتحوا الخطة لتغيير المستهدف أو قاعدة الإتقان، أو لكتابة ما ستجرّبونه، أو لإغلاق التنبيه بملاحظة.",
            "The last results of an objective in the IEP of {student} are not better than those before. Open the IEP to change the target or the mastery rule, to write what you will try, or to dismiss the flag with a note.")
            { InAppOnly = true },
        new(NotificationTemplateKeys.IepNoSession, "هدف يحتاج إلى مراجعة: بلا جلسات منذ مدة", "An objective needs review: no session for some time",
            "لم يُعمل على أحد أهداف الخطة التربوية الفردية للطالب {student} في أي جلسة منذ مدة. يزول التنبيه بعد أول جلسة موقّعة يُعمل فيها عليه. ويمكنكم في الخطة كتابة ما ستجرّبونه، أو إغلاق التنبيه بملاحظة.",
            "An objective in the IEP of {student} was not worked on in a session for some time. The flag clears after the next signed session that works on it. In the IEP you can also write what you will try, or dismiss the flag with a note.")
            { InAppOnly = true },
        new(NotificationTemplateKeys.ClassScheduleApproved, "اعتماد الجدول الأسبوعي للجلسات", "Your Class Schedule is approved",
            "اعتُمد الجدول الأسبوعي للجلسات من {from} إلى {to}. عدد جلساتكم فيه: {count}.",
            "The Class Schedule from {from} to {to} was approved. Your sessions in it: {count}.")
        {
            // Nothing about the week leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.ClassScheduleApproved, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.ClassScheduleChanged, "تعديل على جدول جلساتكم", "Your Class Schedule changed",
            "عُدّل الجدول المعتمد للأسبوع الذي يبدأ في {from}، وفيه ما يخص جلساتكم. افتحوا جلساتكم للاطلاع عليه.",
            "The approved week that starts on {from} changed, and it concerns your sessions. Open them to see it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepDayOffSessions, "جلسات تحتاج إلى إعادة جدولة", "Sessions need rescheduling",
            "أُضيف يوم إجازة ({name}) من {from} إلى {to}. عدد الجلسات التي تنتظر قراركم: {count}.",
            "A Day off was added ({name}), from {from} to {to}. Sessions that need a decision: {count}.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepAbsenceSessions, "جلسات تحتاج إلى إعادة جدولة", "Sessions need rescheduling",
            "سُجّل غياب {teacher} من {from} إلى {to}. عدد الجلسات التي تنتظر قراركم: {count}.",
            "{teacher} is marked absent from {from} to {to}. Sessions that need a decision: {count}.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionsToReassign, "جلسات بحاجة إلى مقدّم جديد", "Sessions to give to somebody else",
            "غادر مقدّم إحدى خدمات الجلسات فريقَ رعاية الطالب {student}. اختاروا مقدّمًا جديدًا للخدمة، وتنتقل إليه جلساتها المخطط لها.",
            "The provider of a session service of {student} left the care team. Set a new provider, and the Planned sessions go to them.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepWeekChanged, "تغيير في جلسات الأيام القريبة", "A session in the coming days changed",
            "تغيّرت جلسة قريبة للطالب {student}. افتحوا جلسات الأسبوع للاطلاع على التغيير.",
            "A session of {student} in the coming days changed. Open the week to see it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepSessionOffDay, "جلسة لم تعد في يومها", "A session is no longer on its day",
            "لم تعد جلسة الطالب {student} في يوم {date}.", "A session of {student} is no longer on {date}.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepToRead, "الخطة الفردية متاحة لكم", "The IEP is available to you",
            "أتاحت لكم المدرسة الاطلاع على الخطة التربوية الفردية للطالب {student}.", "The school has made the IEP of {student} available to you.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.IepToRead, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.IepNewsToRead, "جديد في الخطة الفردية", "Something new in the IEP",
            "في الخطة التربوية الفردية للطالب {student} ما هو جديد للاطلاع.", "There is something new to read in the IEP of {student}.")
        {
            Outside = new(NotificationTemplateKeys.IepNewsToRead, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.IepReportPublished, "تقرير تقدّم جديد", "A new progress report",
            "نشرت المدرسة تقريرًا عن تقدّم الطالب {student}. يمكنكم قراءته الآن.", "The school has published a report on the progress of {student}. You can read it now.")
        {
            // Nothing about the child leaves the app: the link only.
            Outside = new(NotificationTemplateKeys.IepReportPublished, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.IepReportUpdated, "حُدّث تقرير التقدّم", "The progress report was updated",
            "حدّثت المدرسة تقرير التقدّم. يمكنكم قراءة النسخة الجديدة الآن.", "The school has updated the progress report. You can read the new version now.")
        {
            Outside = new(NotificationTemplateKeys.IepReportUpdated, "مسارة", "Masara", "{link}", "{link}"),
        },
        new(NotificationTemplateKeys.IepReportWithdrawn, "سُحب تقرير تقدّم", "A progress report was withdrawn",
            "سحبت المدرسة أحد تقارير التقدّم، ولم يعد متاحًا لكم.", "The school has withdrawn a progress report. You can no longer read it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepNoticeStarted, "الخطة الفردية تقترب من نهايتها", "An IEP is near its end",
            "آخر يوم في الخطة التربوية الفردية للطالب {student} هو {date}. افتحوا الخطة للاطلاع على ما لم يكتمل بعد.",
            "The last day of the IEP of {student} is {date}. Open it to see what is not finished yet.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepReviewReminder, "نهاية الفصل الدراسي ومراجعة الخطة الفردية", "End of term: an IEP you can review",
            "ينتهي الفصل الدراسي يوم {date}. يمكنكم تسجيل مراجعة للخطة التربوية الفردية للطالب {student} إن رأيتم ذلك مفيدًا.",
            "The term ends on {date}. You can record a review of the IEP of {student} if you find it useful.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepProvidersToSet, "خطة فردية انتقلت إلى فرعكم", "An IEP moved to your branch",
            "انتقل الطالب {student} إلى فرعكم ومعه خطته التربوية الفردية المفعّلة. اختاروا مقدّمين جددًا لخدمات الجلسات وأعيدوا إسناد الجلسات المخطط لها، وراجعوا ما ينتظر قراركم في الخطة.",
            "{student} moved to your branch with an Active IEP. Set new providers for its session services and reassign the Planned sessions, and see what else waits on it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepStudentLeft, "غادر الطالب وخطته الفردية ما زالت قائمة", "A student left and the IEP is still open",
            "غادر الطالب {student} المدرسة. تبقى خطته التربوية الفردية كما هي إلى أن تقرروا بشأنها.",
            "{student} left the school. The IEP stays as it is until you decide about it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepEligibilityChanged, "نتيجة إعادة التشخيص والخطة الفردية المفعّلة", "Re-diagnosis of a student with an Active IEP",
            "اعتُمدت إعادة تشخيص الطالب {student} بنتيجة «{outcome}». تبقى خطته التربوية الفردية مفعّلة إلى أن تقرروا بشأنها.",
            "The re-diagnosis of {student} was approved with the outcome {outcome}. The IEP stays Active until you decide about it.") { InAppOnly = true },
        new(NotificationTemplateKeys.IepClassAccommodations, "تسهيلات طالب في صفكم", "Accommodations of a student in your group",
            "أُضيفت تسهيلات للطالب {student} أو تغيّرت. اطّلعوا على ما ينطبق منها الآن في الصف.",
            "The accommodations of {student} are new or were changed. See which ones apply in class now.") { InAppOnly = true },
        new(NotificationTemplateKeys.SupervisorAppointmentMade, "تعيين مشرف بانتظار موافقتكم", "A Supervisor waits for your approval",
            "عُيّن {user} مشرفًا للتربية الخاصة في {branch} من قِبل {by}. التعيين بانتظار موافقتكم.",
            "{by} appointed {user} as Supervisor in {branch}. The appointment waits for your approval.") { InAppOnly = true },
        new(NotificationTemplateKeys.SupervisorAppointmentApproved, "الموافقة على تعيين مشرف", "Appointment approved",
            "وافق {by} على تعيين {user} مشرفًا للتربية الخاصة في {branch}.",
            "{by} approved the appointment of {user} as Supervisor in {branch}.") { InAppOnly = true },
        new(NotificationTemplateKeys.SupervisorAppointmentDeclined, "رفض تعيين مشرف", "Appointment declined",
            "رفض {by} تعيين {user} مشرفًا للتربية الخاصة في {branch}. السبب: {reason}",
            "{by} declined the appointment of {user} as Supervisor in {branch}. Reason: {reason}") { InAppOnly = true },

        // To somebody without an account, and about data that is gone: no name of the student, no diagnosis and no grade.
        new(NotificationTemplateKeys.ErasureExtended, "طلب حذف البيانات", "Your request to erase data",
            "يحتاج الرد على طلب حذف البيانات الذي قدمتموه يوم {requested} إلى وقت أطول. يصلكم الرد في موعد أقصاه {due}. السبب: {reason}",
            "The answer to the request to erase data that you made on {requested} takes longer. You get it by {due} at the latest. The reason: {reason}"),
        new(NotificationTemplateKeys.ErasureRefused, "طلب حذف البيانات", "Your request to erase data",
            "لم يُقبل طلب حذف البيانات الذي قدمتموه يوم {requested}. السبب: {reason}.",
            "The request to erase data that you made on {requested} was refused. The reason: {reason}."),
        new(NotificationTemplateKeys.ErasureApproved, "حُذفت البيانات", "The data was erased",
            "حُذفت البيانات التي طلبتم حذفها يوم {requested}. تُحذف آخر نسخة احتياطية ما زالت تحتوي على البيانات المحذوفة في موعد أقصاه {backupDay}.",
            "The data that you asked to erase on {requested} was erased. Backups that still hold the erased data are deleted by {backupDay} at the latest."),
        new(NotificationTemplateKeys.ErasureApprovedMedicalKept, "حُذفت البيانات", "The data was erased",
            "حُذفت البيانات التي طلبتم حذفها يوم {requested}، ما عدا السجلات الطبية: تُحفظ حتى {until} لأن النظام يحدد مدة لحفظها. تُحذف آخر نسخة احتياطية ما زالت تحتوي على البيانات المحذوفة في موعد أقصاه {backupDay}.",
            "The data that you asked to erase on {requested} was erased, except the medical records: they are kept until {until}, because the law sets a period for them. Backups that still hold the erased data are deleted by {backupDay} at the latest."),
        new(NotificationTemplateKeys.ErasurePeriodsEnded, "انتهت مدة حفظ بيانات طلاب", "The data of some students was kept long enough",
            "انتهت مدة حفظ بيانات طلاب غادروا المدرسة، وعددهم {count}. راجعوا القائمة: لا يُحذف شيء قبل تأكيدكم.",
            "The period for keeping the data of students who left has ended for {count} of them. See the list: nothing is erased before you confirm it.") { InAppOnly = true },
    ];

    /// <summary>The default for a channel outside the app.</summary>
    internal static Template OutsideDefaultOf(string key, Channel channel)
    {
        Text text = Defaults.Single(t => t.Key == key);
        text = text.Outside ?? text;
        return Template.Create(key, channel, text.TitleAr, text.TitleEn, text.BodyAr, text.BodyEn);
    }

    public static async Task SeedAsync(NotificationsDbContext db, CancellationToken ct)
    {
        var existing = (await db.Templates.Select(t => new { t.Key, t.Channel }).ToListAsync(ct)).Select(t => (t.Key, t.Channel)).ToHashSet();
        foreach (Text t in Defaults)
        {
            foreach (Channel channel in Enum.GetValues<Channel>())
            {
                bool outside = channel != Channel.InApp;
                if (!existing.Contains((t.Key, channel)) && !(outside && t.InAppOnly))
                {
                    Text text = outside ? t.Outside ?? t : t;
                    db.Templates.Add(Template.Create(t.Key, channel, text.TitleAr, text.TitleEn, text.BodyAr, text.BodyEn));
                }
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
