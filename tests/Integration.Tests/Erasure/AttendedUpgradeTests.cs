using BuildingBlocks;
using Integration.Tests.Acceptance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Erasure;

/// <summary>The migration says of everybody who is there whether they were ever at the school, by what is known: their status, an enrolment, and what the audit log says of
/// an earlier status. It runs on a database of the test's own.</summary>
public sealed class AttendedUpgradeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Before = "20261228055423_ErasureRequestsAndHolds";

    [Fact]
    public async Task WhoWasActiveOrLeftOnce_IsFound() =>
        await Factory.WithOwnDatabaseAsync(async connection =>
        {
            using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection", connection));
            await using AsyncServiceScope services = host.Services.CreateAsyncScope();
            DbContext students = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType))
                .Single(c => c.Model.GetDefaultSchema() == "students");
            await students.GetService<IMigrator>().MigrateAsync(Before);

            // 1: an applicant. 2: Active. 3: left. 4: an applicant who has an enrolment. 5: an applicant whom the log knows as Active, and who left then.
            await students.Database.ExecuteSqlRawAsync("""
                insert into students.students ("Id", "StudentNumber", "BranchId", "FullNameAr", "Gender", "NationalityId", "IdType", "IdNumber", "DateOfBirth", "Status", "CreatedAt", "LeftAt")
                select id::uuid, right(id, 12), gen_random_uuid(), 'n', 1, (select "Id" from students.nationalities limit 1), 1, right(id, 12), '2015-01-01', status, now(), left_at
                from (values
                    ('00000000-0000-0000-0000-000000000001', 1, null), ('00000000-0000-0000-0000-000000000002', 2, null),
                    ('00000000-0000-0000-0000-000000000003', 3, '2025-06-30 10:00:00Z'::timestamptz), ('00000000-0000-0000-0000-000000000004', 1, null),
                    ('00000000-0000-0000-0000-000000000005', 1, null)) v (id, status, left_at);
                insert into students.enrolments ("Id", "StudentId", "AcademicYearId", "BranchId", "GradeId", "GroupId", "StartTermId", "Status", "CreatedAt")
                values (gen_random_uuid(), '00000000-0000-0000-0000-000000000004', gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 3, now());
                insert into shared.audit_logs (id, action, entity_name, entity_id, old_values, new_values, timestamp) values
                    (gen_random_uuid(), 1, 'Student', '00000000-0000-0000-0000-000000000001', null, jsonb_build_object('Status', 1), now()),
                    (gen_random_uuid(), 2, 'Student', '00000000-0000-0000-0000-000000000005', jsonb_build_object('Status', 2),
                        jsonb_build_object('Status', 3, 'LeftAt', '2024-01-02T03:04:05+00:00'), now()),
                    (gen_random_uuid(), 2, 'Student', '00000000-0000-0000-0000-000000000005', jsonb_build_object('Status', 3), jsonb_build_object('Status', 1, 'LeftAt', null), now())
                """);
            await students.Database.MigrateAsync();

            await using NpgsqlConnection open = new(connection);
            await open.OpenAsync();
            await using NpgsqlCommand command = new("""
                select string_agg(concat(right(s."Id"::text, 1), case when s."HasAttended" then '+' else '-' end, to_char(s."LastLeftAt" at time zone 'utc', 'YYYY-MM-DD')), ' ' order by s."Id")
                from students.students s where s."Id" <= '00000000-0000-0000-0000-000000000005'
                """, open);
            Assert.Equal("1- 2+ 3+2025-06-30 4+ 5+2024-01-02", (string)(await command.ExecuteScalarAsync())!);
        });
}
