using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;

namespace Notifications.Infrastructure.Seeding;

/// <summary>The default text of every event (F3, G1), the same on each channel unless it has another one
/// for outside the app; edited later on the templates screen. Placeholders: {student}, {number}, {grade}, {group},
/// {branch}, {what}, {code}, {minutes}, {title}, {link}.</summary>
internal static class TemplateSeeder
{
    private sealed record Text(string Key, string TitleAr, string TitleEn, string BodyAr, string BodyEn, string? OutsideBodyAr = null, string? OutsideBodyEn = null);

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
        // Outside the app: only that there is a message, and where to read it.
        new(NotificationTemplateKeys.ConversationMessagePosted, "رسالة جديدة", "New message",
            "رسالة جديدة بخصوص الطالب {student} في محادثة: {title}.", "There is a new message about {student} in: {title}.",
            "لديكم رسالة جديدة بخصوص الطالب {student}. لقراءتها: {link}", "You have a new message about {student}. Read it here: {link}"),
    ];

    public static async Task SeedAsync(NotificationsDbContext db, CancellationToken ct)
    {
        var existing = (await db.Templates.Select(t => new { t.Key, t.Channel }).ToListAsync(ct)).Select(t => (t.Key, t.Channel)).ToHashSet();
        foreach (Text t in Defaults)
        {
            foreach (Channel channel in Enum.GetValues<Channel>())
            {
                if (!existing.Contains((t.Key, channel)))
                {
                    bool outside = channel != Channel.InApp;
                    db.Templates.Add(Template.Create(t.Key, channel, t.TitleAr, t.TitleEn,
                        outside ? t.OutsideBodyAr ?? t.BodyAr : t.BodyAr, outside ? t.OutsideBodyEn ?? t.BodyEn : t.BodyEn));
                }
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
