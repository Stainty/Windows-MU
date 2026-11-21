using System;
using System.Collections.Generic;
using System.IO;
using FastFolders.Core.Models;
using Microsoft.Data.Sqlite;

namespace FastFolders.Core.Database
{
    public class DatabaseManager
    {
        private readonly string _connectionString;

        public string DatabasePath { get; }

        public DatabaseManager(string dbPath)
        {
            DatabasePath = dbPath;
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate
            };
            _connectionString = builder.ConnectionString;
        }

        public void InitializeSchema()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                PRAGMA journal_mode = WAL;

                CREATE TABLE IF NOT EXISTS Folders (
                    Id TEXT PRIMARY KEY,
                    DisplayName TEXT NOT NULL,
                    Style TEXT NOT NULL,
                    CreatedAt TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Items (
                    Id TEXT PRIMARY KEY,
                    FolderId TEXT,
                    DisplayName TEXT NOT NULL,
                    Kind TEXT NOT NULL,
                    RelativeStoragePath TEXT,
                    ShortcutRelativePath TEXT,
                    OrderIndex INTEGER NOT NULL DEFAULT 0,
                    CreatedAt TEXT NOT NULL,
                    IsMissing INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY(FolderId) REFERENCES Folders(Id) ON DELETE SET NULL
                );

                CREATE INDEX IF NOT EXISTS IX_Items_FolderId ON Items(FolderId);
                CREATE INDEX IF NOT EXISTS IX_Items_OrderIndex ON Items(FolderId, OrderIndex);

                CREATE TABLE IF NOT EXISTS Operations (
                    Id TEXT PRIMARY KEY,
                    Type TEXT NOT NULL,
                    SourcePath TEXT,
                    TempPath TEXT,
                    DestinationPath TEXT,
                    Status TEXT NOT NULL,
                    CreatedAt TEXT NOT NULL,
                    ErrorMessage TEXT
                );
            ";
            cmd.ExecuteNonQuery();
        }

        public List<FolderModel> GetAllFolders()
        {
            var list = new List<FolderModel>();
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Id, DisplayName, Style, CreatedAt FROM Folders ORDER BY CreatedAt ASC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new FolderModel
                {
                    Id = reader.GetString(0),
                    DisplayName = reader.GetString(1),
                    Style = Enum.TryParse<FolderStyle>(reader.GetString(2), out var st) ? st : FolderStyle.Windows,
                    CreatedAt = DateTime.TryParse(reader.GetString(3), out var dt) ? dt : DateTime.UtcNow
                });
            }
            return list;
        }

        public void UpsertFolder(FolderModel folder)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Folders (Id, DisplayName, Style, CreatedAt)
                VALUES ($id, $name, $style, $created)
                ON CONFLICT(Id) DO UPDATE SET
                    DisplayName = excluded.DisplayName,
                    Style = excluded.Style;
            ";
            cmd.Parameters.AddWithValue("$id", folder.Id);
            cmd.Parameters.AddWithValue("$name", folder.DisplayName);
            cmd.Parameters.AddWithValue("$style", folder.Style.ToString());
            cmd.Parameters.AddWithValue("$created", folder.CreatedAt.ToString("o"));
            cmd.ExecuteNonQuery();
        }

        public void DeleteFolder(string folderId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            // Items are preserved (FolderId becomes NULL due to ON DELETE SET NULL or explicit update)
            cmd.CommandText = @"
                UPDATE Items SET FolderId = NULL WHERE FolderId = $id;
                DELETE FROM Folders WHERE Id = $id;
            ";
            cmd.Parameters.AddWithValue("$id", folderId);
            cmd.ExecuteNonQuery();
        }
    }
}
