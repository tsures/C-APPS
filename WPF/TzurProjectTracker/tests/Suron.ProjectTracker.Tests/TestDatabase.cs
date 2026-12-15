using System;
using System.IO;
using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

/// <summary>
/// Each test gets its own disposable SQLite database. No application or production data is read.
/// </summary>
internal sealed class TestDatabase : IDisposable
{
    public string DirectoryPath { get; }
    public string DatabasePath { get; }
    public ProjectRepository Repository { get; }

    public TestDatabase(bool initialize = true)
    {
        DirectoryPath = Path.Combine(Path.GetTempPath(), "SuronProjectTrackerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
        DatabasePath = Path.Combine(DirectoryPath, "test.db");
        Repository = new ProjectRepository(DatabasePath);

        if (initialize)
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                   {
                       DataSource = DatabasePath,
                       Mode = SqliteOpenMode.ReadWriteCreate,
                       Pooling = false
                   }.ToString()))
            {
                connection.Open();
            }
            Repository.Initialize();
        }
    }

    public ProjectRecord AddProject(string name = "Test project")
    {
        var project = new ProjectRecord { Name = name };
        Repository.SaveProject(project);
        return project;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, recursive: true);
    }
}
