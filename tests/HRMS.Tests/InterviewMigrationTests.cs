using Microsoft.Data.SqlClient;
using Xunit;

namespace HRMS.Tests;

public sealed class InterviewMigrationTests
{
    [Fact]
    public async Task Migration_is_repeatable_preserves_legacy_and_enforces_constraints()
    {
        var server=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HRMS_TEST_SQL_SERVER")??"Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=True"){InitialCatalog="master"};
        var name="HRMS_Tests_"+Guid.NewGuid().ToString("N");
        await using var master=new SqlConnection(server.ConnectionString);await master.OpenAsync();
        async Task Execute(SqlConnection db,string sql){await using var command=db.CreateCommand();command.CommandText=sql;command.CommandTimeout=120;await command.ExecuteNonQueryAsync();}
        await Execute(master,$"CREATE DATABASE [{name}]");
        try
        {
            server.InitialCatalog=name;await using var db=new SqlConnection(server.ConnectionString);await db.OpenAsync();
            // Faithful pre-migration recruitment column types, feedback check/FKs and indexes.
            // All constraints remain enabled (unlike the sparse business-rule fixtures).
            await Execute(db,"""
                CREATE TABLE companies(id bigint PRIMARY KEY);
                CREATE TABLE positions(id bigint PRIMARY KEY);
                CREATE TABLE job_vacancies(id bigint PRIMARY KEY);
                CREATE TABLE users(id bigint PRIMARY KEY);
                CREATE TABLE employees(id bigint PRIMARY KEY);
                CREATE TABLE reference_types(id bigint PRIMARY KEY,type_code varchar(100));
                CREATE TABLE reference_values(id bigint IDENTITY PRIMARY KEY,reference_type_id bigint REFERENCES reference_types(id),company_id bigint NULL,value_code varchar(100),value_name nvarchar(200),sort_order int,is_system bit,is_active bit,created_at datetimeoffset);
                CREATE TABLE application_interviews(id bigint PRIMARY KEY,application_id bigint NOT NULL,round_no int NOT NULL,archived_at datetimeoffset NULL,deleted_at datetimeoffset NULL);
                CREATE TABLE application_interviewers(id bigint PRIMARY KEY,interview_id bigint REFERENCES application_interviews(id),interviewer_employee_id bigint NULL REFERENCES employees(id),deleted_at datetimeoffset NULL);
                CREATE TABLE interview_feedback(id bigint PRIMARY KEY,interview_id bigint NOT NULL REFERENCES application_interviews(id),interviewer_employee_id bigint NOT NULL REFERENCES employees(id),overall_score int NOT NULL CHECK(overall_score BETWEEN 1 AND 5),recommendation_id bigint NOT NULL REFERENCES reference_values(id),submitted_at datetimeoffset NOT NULL,deleted_at datetimeoffset NULL);
                CREATE UNIQUE INDEX UX_interview_feedback_employee ON interview_feedback(interview_id,interviewer_employee_id) WHERE deleted_at IS NULL;
                INSERT companies VALUES(1);INSERT positions VALUES(1);INSERT job_vacancies VALUES(1);INSERT users VALUES(1);INSERT employees VALUES(1),(2);
                INSERT reference_types VALUES(1,'INTERVIEW_RECOMMENDATION'),(2,'INTERVIEW_STATUS');
                INSERT reference_values(reference_type_id,value_code) VALUES(1,'HIRE');
                INSERT application_interviews VALUES(1,1,1,NULL,NULL);
                INSERT application_interviewers(id,interview_id,interviewer_employee_id) VALUES(1,1,1);
                INSERT interview_feedback VALUES(1,1,1,4,1,'2025-01-02T03:04:05+08:00',NULL);
                """);
            var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"Database","093_InterviewScorecards.sql")))root=root.Parent;
            Assert.NotNull(root);
            var migration=await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","093_InterviewScorecards.sql"));
            await Execute(db,migration);await Execute(db,migration);
            await Execute(db,await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","094_VerifyInterviewScorecards.sql")));
            var migration095=await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","095_InterviewerAvailabilityAndSelfScheduling.sql"));
            await Execute(db,migration095);await Execute(db,migration095);
            await Execute(db,await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","096_VerifyInterviewerAvailabilityAndSelfScheduling.sql")));
            await Execute(db,"""
                IF NOT EXISTS(SELECT 1 FROM interview_feedback WHERE id=1 AND overall_score=4 AND submitted_at='2025-01-02T03:04:05+08:00' AND scores_json IS NULL AND weighted_score IS NULL) THROW 51020,'Legacy data changed',1;
                IF (SELECT COUNT(*) FROM reference_values WHERE value_code='STRONG_NO_HIRE')<>1 THROW 51021,'Duplicate reference',1;
                INSERT interview_feedback(id,interview_id,interviewer_employee_id) VALUES(2,1,2);
                UPDATE interview_feedback SET scores_json='[]',weighted_score=3.625 WHERE id=2;
                IF NOT EXISTS(SELECT 1 FROM interview_feedback WHERE id=2 AND weighted_score=3.625 AND submitted_at IS NULL AND overall_score IS NULL) THROW 51022,'Draft precision lost',1;
                """);
            await Assert.ThrowsAsync<SqlException>(()=>Execute(db,"INSERT application_interviews(id,application_id,round_no) VALUES(2,1,1)"));
            await Assert.ThrowsAsync<SqlException>(()=>Execute(db,"INSERT interview_feedback_revisions(feedback_id,revision,submission_ciphertext,reason,created_at) VALUES(9999,0,0x00,'Invalid foreign key',SYSDATETIMEOFFSET())"));
            await Assert.ThrowsAsync<SqlException>(()=>Execute(db,"INSERT application_interviewers(id,interview_id,interviewer_employee_id) VALUES(2,1,1)"));
            await Assert.ThrowsAsync<SqlException>(()=>Execute(db,"UPDATE interview_feedback SET weighted_score=6 WHERE id=2"));
            await Assert.ThrowsAsync<SqlException>(()=>Execute(db,"UPDATE interview_feedback SET scores_json='invalid json' WHERE id=2"));
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await Execute(master,$"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]");
        }
    }
}
