using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.SqlClient;

namespace HrmsLogin.Services;

/// <summary>
/// Stores the ASP.NET Core Data Protection key ring in the shared HRMS database.
/// Every application instance therefore encrypts and decrypts with the same keys.
/// Existing file keys are imported once so values written before this migration remain readable.
/// </summary>
public sealed class SqlDataProtectionKeyRepository(
    string connectionString,
    string legacyKeyDirectory) : IXmlRepository
{
    private static readonly object Gate = new();
    private bool _initialized;

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (Gate)
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
            EnsureInitialized(connection);

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT key_xml FROM dbo.data_protection_keys ORDER BY id;";
            using var reader = command.ExecuteReader();
            var keys = new List<XElement>();
            while (reader.Read()) keys.Add(XElement.Parse(reader.GetString(0)));
            return keys;
        }
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        lock (Gate)
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
            EnsureInitialized(connection);
            InsertIfMissing(connection, friendlyName, element.ToString(SaveOptions.DisableFormatting));
        }
    }

    private void EnsureInitialized(SqlConnection connection)
    {
        if (!_initialized)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                IF OBJECT_ID(N'dbo.data_protection_keys', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.data_protection_keys
                    (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_data_protection_keys PRIMARY KEY,
                        friendly_name nvarchar(200) NOT NULL,
                        key_xml nvarchar(max) NOT NULL,
                        created_at datetimeoffset(7) NOT NULL CONSTRAINT DF_data_protection_keys_created_at DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT UQ_data_protection_keys_friendly_name UNIQUE (friendly_name)
                    );
                END;
                """;
            command.ExecuteNonQuery();
            _initialized = true;
        }

        if (!Directory.Exists(legacyKeyDirectory)) return;
        foreach (var path in Directory.EnumerateFiles(legacyKeyDirectory, "key-*.xml", SearchOption.TopDirectoryOnly))
        {
            var xml = File.ReadAllText(path);
            var element = XElement.Parse(xml);
            var friendlyName = element.Attribute("id")?.Value ?? Path.GetFileNameWithoutExtension(path);
            InsertIfMissing(connection, friendlyName, xml);
        }
    }

    private static void InsertIfMissing(SqlConnection connection, string friendlyName, string xml)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            IF NOT EXISTS (SELECT 1 FROM dbo.data_protection_keys WITH (UPDLOCK, HOLDLOCK) WHERE friendly_name = @name)
                INSERT dbo.data_protection_keys (friendly_name, key_xml) VALUES (@name, @xml);
            """;
        command.Parameters.AddWithValue("@name", friendlyName);
        command.Parameters.AddWithValue("@xml", xml);
        command.ExecuteNonQuery();
    }
}
