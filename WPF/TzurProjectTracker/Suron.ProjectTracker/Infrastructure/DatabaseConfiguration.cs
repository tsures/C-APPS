using System;
using System.Configuration;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Suron.ProjectTracker.Infrastructure;

public sealed class DatabaseConfiguration
{
    private const string DatabasePathKey = "DatabasePath";
    private readonly string _configPath;

    public DatabaseConfiguration(string? configPath = null)
    {
        _configPath = Path.GetFullPath(configPath ?? Path.Combine(AppContext.BaseDirectory, "App.config"));
    }

    public string ReadConfiguredPath()
    {
        using var operation = AppLog.Begin("Configuration.ReadConfiguredPath", $"configPath={_configPath}", "DEBUG");
        try
        {
            var configuredPath = OpenConfiguration().AppSettings.Settings[DatabasePathKey]?.Value;
            if (string.IsNullOrWhiteSpace(configuredPath))
                throw new ConfigurationErrorsException($"Missing '{DatabasePathKey}' appSetting in {_configPath}");
            operation.Complete($"configuredPath={configuredPath}");
            return configuredPath;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public string GetDatabasePath() => ResolvePath(ReadConfiguredPath());

    public string ResolvePath(string configuredPath)
    {
        using var operation = AppLog.Begin("Configuration.ResolvePath", "", "DEBUG");
        try
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
                throw new ArgumentException("יש להזין נתיב לקובץ מסד הנתונים.", nameof(configuredPath));

            var expandedPath = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
            var resolvedPath = Path.GetFullPath(expandedPath, Path.GetDirectoryName(_configPath)!);
            operation.Complete($"resolvedPath={resolvedPath}");
            return resolvedPath;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public void SaveDatabasePath(string configuredPath)
    {
        using var operation = AppLog.Begin("Configuration.SaveDatabasePath", $"configPath={_configPath}");
        try
        {
            operation.Stage = "resolving candidate path";
            var resolvedPath = ResolvePath(configuredPath);
            operation.Stage = "validating candidate database";
            ValidateDatabase(resolvedPath);

            // Open the external file again so unrelated appSettings are preserved.
            operation.Stage = "opening external App.config";
            var config = OpenConfiguration();
            var settings = config.AppSettings.Settings;
            var setting = settings[DatabasePathKey];
            if (setting is null)
                settings.Add(DatabasePathKey, configuredPath.Trim());
            else
                setting.Value = configuredPath.Trim();

            operation.Stage = "saving external App.config";
            config.Save(ConfigurationSaveMode.Modified);
            operation.Complete($"savedPath={resolvedPath}");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private Configuration OpenConfiguration()
    {
        if (!File.Exists(_configPath))
            throw new ConfigurationErrorsException($"Configuration file not found: {_configPath}");

        return ConfigurationManager.OpenMappedExeConfiguration(
            new ExeConfigurationFileMap { ExeConfigFilename = _configPath },
            ConfigurationUserLevel.None);
    }

    internal static void ValidateDatabase(string databasePath)
    {
        using var operation = AppLog.Begin("Configuration.ValidateDatabase", $"databasePath={databasePath}");
        try
        {
            if (!File.Exists(databasePath))
                throw new FileNotFoundException($"קובץ מסד הנתונים לא נמצא או אינו נגיש:\n{databasePath}", databasePath);

            // Inspect the candidate without creating it or changing its schema/data.
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 5
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*) FROM sqlite_master
                WHERE type = 'table' AND name COLLATE NOCASE IN
                    ('Customers', 'Projects', 'Tasks', 'ProjectUpdates', 'TaskUpdates', 'ActivityLog');
                """;
            if (Convert.ToInt64(command.ExecuteScalar()) != 6)
                throw new InvalidDataException($"הקובץ אינו מסד נתונים תקין של מנהל הפרויקטים (חסרות טבלאות נדרשות):\n{databasePath}");
            operation.Complete("six required tables found; read-only validation");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }
}
