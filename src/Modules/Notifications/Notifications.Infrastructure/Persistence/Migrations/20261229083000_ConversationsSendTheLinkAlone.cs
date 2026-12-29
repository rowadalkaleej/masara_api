using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <summary>The default texts of conversations outside the app named the student, and they are the link alone.</summary>
internal partial class _20261229083000_ConversationsSendTheLinkAlone : Migration
{
    /// <summary>The key with the four texts that were the default outside the app. Channel 1 is the app.</summary>
    private const string Before = """
        (VALUES
            ('conversations.message_posted', 'رسالة جديدة', 'New message',
                'لديكم رسالة جديدة بخصوص الطالب {student}. لقراءتها: {link}', 'You have a new message about {student}. Read it here: {link}'),
            ('conversations.activity_request', 'أنشطة للمنزل', 'Activities for home',
                'لديكم طلب جديد بخصوص الطالب {student}. لقراءته: {link}', 'You have a new request about {student}. Read it here: {link}'),
            ('conversations.overdue', 'محادثة متأخرة', 'Overdue conversation',
                'محادثة بخصوص الطالب {student} تنتظر ردكم. للرد عليها: {link}', 'A conversation about {student} waits for your answer. Answer it here: {link}')
        ) AS b (key, title_ar, title_en, body_ar, body_en)
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The seeder leaves a template that is there as it is. One with a text in the school's own words stays.
        migrationBuilder.Sql($$"""
            UPDATE notifications.templates t SET "TitleAr" = 'مسارة', "TitleEn" = 'Masara', "BodyAr" = '{link}', "BodyEn" = '{link}'
            FROM {{Before}}
            WHERE t."Key" = b.key AND t."Channel" <> 1
                AND (t."TitleAr", t."TitleEn", t."BodyAr", t."BodyEn") = (b.title_ar, b.title_en, b.body_ar, b.body_en);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($$"""
            UPDATE notifications.templates t SET "TitleAr" = b.title_ar, "TitleEn" = b.title_en, "BodyAr" = b.body_ar, "BodyEn" = b.body_en
            FROM {{Before}}
            WHERE t."Key" = b.key AND t."Channel" <> 1
                AND (t."TitleAr", t."TitleEn", t."BodyAr", t."BodyEn") = ('مسارة', 'Masara', '{link}', '{link}');
            """);
    }
}
