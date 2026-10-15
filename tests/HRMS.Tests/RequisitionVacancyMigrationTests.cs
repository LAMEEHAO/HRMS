using Microsoft.Data.SqlClient;
using Xunit;

namespace HRMS.Tests;

public sealed class RequisitionVacancyMigrationTests
{
    [Fact]
    public async Task Combined_requisition_migration_requires_approval_preserves_legacy_and_is_repeatable()
    {
        var server = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HRMS_TEST_SQL_SERVER")
            ?? "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=True") { InitialCatalog = "master" };
        var name = "HRMS_Tests_" + Guid.NewGuid().ToString("N");
        await using var master = new SqlConnection(server.ConnectionString); await master.OpenAsync();
        async Task Execute(SqlConnection db,string sql) { await using var cmd = db.CreateCommand(); cmd.CommandTimeout = 120; cmd.CommandText = sql; await cmd.ExecuteNonQueryAsync(); }
        await Execute(master,$"CREATE DATABASE [{name}]");
        try
        {
            server.InitialCatalog = name; await using var db = new SqlConnection(server.ConnectionString); await db.OpenAsync();
            await Execute(db,"""
                CREATE TABLE companies(id bigint PRIMARY KEY); CREATE TABLE users(id bigint PRIMARY KEY);
                CREATE TABLE departments(id bigint PRIMARY KEY); CREATE TABLE positions(id bigint PRIMARY KEY); CREATE TABLE reference_values(id bigint PRIMARY KEY);
                INSERT companies VALUES(1); INSERT users VALUES(1); INSERT departments VALUES(1); INSERT positions VALUES(1); INSERT reference_values VALUES(1);
                CREATE TABLE job_requisitions(id bigint PRIMARY KEY,company_id bigint REFERENCES companies(id),
                    department_id bigint NOT NULL REFERENCES departments(id),position_id bigint NOT NULL REFERENCES positions(id),
                    reason_id bigint NOT NULL REFERENCES reference_values(id),justification nvarchar(2000), row_version rowversion);
                CREATE INDEX IX_existing ON job_requisitions(company_id) INCLUDE(position_id,department_id);
                CREATE TABLE job_vacancies(id bigint PRIMARY KEY,requisition_id bigint REFERENCES job_requisitions(id));
                INSERT job_requisitions(id,company_id,department_id,position_id,reason_id,justification) VALUES(1,1,1,1,1,N'Legacy text retained');
                INSERT job_vacancies VALUES(1,1),(2,1);
                SELECT id,company_id,department_id,position_id,reason_id,justification,row_version INTO #before FROM job_requisitions;
                """);
            var root = new DirectoryInfo(AppContext.BaseDirectory); while(root != null && !File.Exists(Path.Combine(root.FullName,"Database","097_CombinedRequisitionVacancy.sql"))) root = root.Parent;
            Assert.NotNull(root);
            var migration = await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","097_CombinedRequisitionVacancy.sql"));
            var denied = await Assert.ThrowsAsync<SqlException>(() => Execute(db,migration)); Assert.Equal(55971,denied.Number);
            await Execute(db,"EXEC sys.sp_set_session_context @key=N'HRMS_CombinedRequisitionApproved',@value=1");
            await Execute(db,migration); await Execute(db,migration);
            await Execute(db,await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","098_VerifyCombinedRequisitionVacancy.sql")));
            await Execute(db,"""
                IF EXISTS(SELECT * FROM #before EXCEPT SELECT id,company_id,department_id,position_id,reason_id,justification,row_version FROM job_requisitions) THROW 51020,'Original data changed',1;
                IF (SELECT COUNT(*) FROM job_vacancies) <> 2 THROW 51021,'Historical relationships changed',1;
                INSERT job_requisitions(id,company_id,justification) VALUES(2,1,N'Incomplete draft');
                INSERT requisition_vacancy_drafts(requisition_id,company_id,created_by,creation_key,details_ciphertext,updated_at)
                    VALUES(2,1,1,'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',0x010203,SYSDATETIMEOFFSET());
                """);
            await Assert.ThrowsAsync<SqlException>(() => Execute(db,"INSERT requisition_vacancy_drafts(requisition_id,company_id,created_by,creation_key,details_ciphertext,updated_at) VALUES(99,1,1,NEWID(),0x01,SYSDATETIMEOFFSET())"));
            await Assert.ThrowsAsync<SqlException>(() => Execute(db,"UPDATE requisition_vacancy_drafts SET salary_completed_at=SYSDATETIMEOFFSET() WHERE requisition_id=2"));
            await Execute(db,"INSERT job_requisitions(id,company_id) VALUES(3,1)");
            await Assert.ThrowsAsync<SqlException>(() => Execute(db,"INSERT requisition_vacancy_drafts(requisition_id,company_id,created_by,creation_key,details_ciphertext,updated_at) VALUES(3,1,1,'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',0x01,SYSDATETIMEOFFSET())"));
            await Execute(db,await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","098_VerifyCombinedRequisitionVacancy.sql")));
        }
        finally
        {
            SqlConnection.ClearAllPools(); await Execute(master,$"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]");
        }
    }
}
