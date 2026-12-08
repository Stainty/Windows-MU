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
        private readonly object _writeLock = new();

        public string DatabasePath { get; }

        public DatabaseManager(string dbPath)
        {
            DatabasePath = dbPath;
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                DefaultTimeout = 5
            };
            _connectionString = builder.ConnectionString;
        }

        private SqliteConnection OpenConnection()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA busy_timeout = 5000;";
            pragma.ExecuteNonQuery();
            return connection;
        }

        public void InitializeSchema()
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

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
        }

        public List<FolderModel> GetAllFolders()
        {
            var list = new List<FolderModel>();
            using var connection = OpenConnection();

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
            lock (_writeLock)
            {
                using var connection = OpenConnection();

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
        }

        public FolderModel? GetFolderById(string folderId)
        {
            using var connection = OpenConnection();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Id, DisplayName, Style, CreatedAt FROM Folders WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", folderId);

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return new FolderModel
                {
                    Id = reader.GetString(0),
                    DisplayName = reader.GetString(1),
                    Style = Enum.TryParse<FolderStyle>(reader.GetString(2), out var st) ? st : FolderStyle.Windows,
                    CreatedAt = DateTime.TryParse(reader.GetString(3), out var dt) ? dt : DateTime.UtcNow
                };
            }
            return null;
        }

        public void UpdateFolderDisplayName(string folderId, string newDisplayName)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Folders SET DisplayName = $name WHERE Id = $id";
                cmd.Parameters.AddWithValue("$name", newDisplayName);
                cmd.Parameters.AddWithValue("$id", folderId);
                cmd.ExecuteNonQuery();
            }
        }

        public void UpdateFolderStyle(string folderId, FolderStyle style)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Folders SET Style = $style WHERE Id = $id";
                cmd.Parameters.AddWithValue("$style", style.ToString());
                cmd.Parameters.AddWithValue("$id", folderId);
                cmd.ExecuteNonQuery();
            }
        }

        public FolderStyle ToggleFolderStyle(string folderId)
        {
            lock (_writeLock)
            {
                var folder = GetFolderById(folderId);
                if (folder == null) return FolderStyle.Windows;

                var newStyle = folder.Style == FolderStyle.Windows ? FolderStyle.Custom : FolderStyle.Windows;
                UpdateFolderStyle(folderId, newStyle);
                return newStyle;
            }
        }

        public List<ItemModel> GetItemsByFolderId(string folderId)
        {
            var list = new List<ItemModel>();
            using var connection = OpenConnection();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, FolderId, DisplayName, Kind, RelativeStoragePath, ShortcutRelativePath, OrderIndex, CreatedAt, IsMissing
                FROM Items
                WHERE FolderId = $folderId
                ORDER BY OrderIndex ASC, CreatedAt ASC
            ";
            cmd.Parameters.AddWithValue("$folderId", folderId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new ItemModel
                {
                    Id = reader.GetString(0),
                    FolderId = reader.IsDBNull(1) ? null : reader.GetString(1),
                    DisplayName = reader.GetString(2),
                    Kind = Enum.TryParse<ItemKind>(reader.GetString(3), out var k) ? k : ItemKind.StoredFile,
                    RelativeStoragePath = reader.IsDBNull(4) ? null : reader.GetString(4),
                    ShortcutRelativePath = reader.IsDBNull(5) ? null : reader.GetString(5),
                    OrderIndex = reader.GetInt32(6),
                    CreatedAt = DateTime.TryParse(reader.GetString(7), out var dt) ? dt : DateTime.UtcNow,
                    IsMissing = reader.GetInt32(8) != 0
                });
            }
            return list;
        }

        public ItemModel? GetItemById(string itemId)
        {
            using var connection = OpenConnection();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, FolderId, DisplayName, Kind, RelativeStoragePath, ShortcutRelativePath, OrderIndex, CreatedAt, IsMissing
                FROM Items
                WHERE Id = $id
            ";
            cmd.Parameters.AddWithValue("$id", itemId);

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return new ItemModel
                {
                    Id = reader.GetString(0),
                    FolderId = reader.IsDBNull(1) ? null : reader.GetString(1),
                    DisplayName = reader.GetString(2),
                    Kind = Enum.TryParse<ItemKind>(reader.GetString(3), out var k) ? k : ItemKind.StoredFile,
                    RelativeStoragePath = reader.IsDBNull(4) ? null : reader.GetString(4),
                    ShortcutRelativePath = reader.IsDBNull(5) ? null : reader.GetString(5),
                    OrderIndex = reader.GetInt32(6),
                    CreatedAt = DateTime.TryParse(reader.GetString(7), out var dt) ? dt : DateTime.UtcNow,
                    IsMissing = reader.GetInt32(8) != 0
                };
            }
            return null;
        }

        public void DeleteFolder(string folderId)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();
                using var tx = connection.BeginTransaction();

                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                // Items are preserved (FolderId becomes NULL due to ON DELETE SET NULL or explicit update)
                cmd.CommandText = @"
                    UPDATE Items SET FolderId = NULL WHERE FolderId = $id;
                    DELETE FROM Folders WHERE Id = $id;
                ";
                cmd.Parameters.AddWithValue("$id", folderId);
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
        }

        public void SetItemMissing(string itemId, bool isMissing)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Items SET IsMissing = $isMissing WHERE Id = $id";
                cmd.Parameters.AddWithValue("$isMissing", isMissing ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", itemId);
                cmd.ExecuteNonQuery();
            }
        }

        public void InsertItem(ItemModel item)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = @"
                INSERT INTO Items (Id, FolderId, DisplayName, Kind, RelativeStoragePath, ShortcutRelativePath, OrderIndex, CreatedAt, IsMissing)
                VALUES ($id, $folderId, $name, $kind, $relStorage, $relShortcut, $orderIndex, $created, $isMissing);
            ";
                cmd.Parameters.AddWithValue("$id", item.Id);
                cmd.Parameters.AddWithValue("$folderId", (object?)item.FolderId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$name", item.DisplayName);
                cmd.Parameters.AddWithValue("$kind", item.Kind.ToString());
                cmd.Parameters.AddWithValue("$relStorage", (object?)item.RelativeStoragePath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$relShortcut", (object?)item.ShortcutRelativePath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$orderIndex", item.OrderIndex);
                cmd.Parameters.AddWithValue("$created", item.CreatedAt.ToString("o"));
                cmd.Parameters.AddWithValue("$isMissing", item.IsMissing ? 1 : 0);
                cmd.ExecuteNonQuery();
            }
        }

        public void CompleteImportItem(ItemModel item, string opId)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();
                using var tx = connection.BeginTransaction();

                using (var insertCmd = connection.CreateCommand())
                {
                    insertCmd.Transaction = tx;
                    insertCmd.CommandText = @"
                        INSERT INTO Items (Id, FolderId, DisplayName, Kind, RelativeStoragePath, ShortcutRelativePath, OrderIndex, CreatedAt, IsMissing)
                        VALUES ($id, $folderId, $name, $kind, $relStorage, $relShortcut, $orderIndex, $created, $isMissing);
                    ";
                    insertCmd.Parameters.AddWithValue("$id", item.Id);
                    insertCmd.Parameters.AddWithValue("$folderId", (object?)item.FolderId ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("$name", item.DisplayName);
                    insertCmd.Parameters.AddWithValue("$kind", item.Kind.ToString());
                    insertCmd.Parameters.AddWithValue("$relStorage", (object?)item.RelativeStoragePath ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("$relShortcut", (object?)item.ShortcutRelativePath ?? DBNull.Value);
                    insertCmd.Parameters.AddWithValue("$orderIndex", item.OrderIndex);
                    insertCmd.Parameters.AddWithValue("$created", item.CreatedAt.ToString("o"));
                    insertCmd.Parameters.AddWithValue("$isMissing", item.IsMissing ? 1 : 0);
                    insertCmd.ExecuteNonQuery();
                }

                using (var opCmd = connection.CreateCommand())
                {
                    opCmd.Transaction = tx;
                    opCmd.CommandText = "UPDATE Operations SET Status = $status, ErrorMessage = NULL WHERE Id = $opId";
                    opCmd.Parameters.AddWithValue("$status", OperationStatus.Completed.ToString());
                    opCmd.Parameters.AddWithValue("$opId", opId);
                    opCmd.ExecuteNonQuery();
                }

                tx.Commit();
            }
        }

        public int GetMaxOrderIndex(string folderId)
        {
            using var connection = OpenConnection();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(MAX(OrderIndex), -1) FROM Items WHERE FolderId = $folderId";
            cmd.Parameters.AddWithValue("$folderId", folderId);
            var result = cmd.ExecuteScalar();
            return Convert.ToInt32(result);
        }

        public void UpdateItemOrder(string itemId, int newOrderIndex)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Items SET OrderIndex = $orderIndex WHERE Id = $id";
                cmd.Parameters.AddWithValue("$orderIndex", newOrderIndex);
                cmd.Parameters.AddWithValue("$id", itemId);
                cmd.ExecuteNonQuery();
            }
        }

        public void UpdateItemsOrder(IList<string> orderedItemIds)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();
                using var tx = connection.BeginTransaction();

                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE Items SET OrderIndex = $orderIndex WHERE Id = $id";
                var pOrder = cmd.Parameters.Add("$orderIndex", SqliteType.Integer);
                var pId = cmd.Parameters.Add("$id", SqliteType.Text);

                for (int i = 0; i < orderedItemIds.Count; i++)
                {
                    pOrder.Value = i;
                    pId.Value = orderedItemIds[i];
                    cmd.ExecuteNonQuery();
                }

                tx.Commit();
            }
        }

        public void UpdateItemDisplayName(string itemId, string displayName)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Items SET DisplayName = $displayName WHERE Id = $id";
                cmd.Parameters.AddWithValue("$displayName", displayName);
                cmd.Parameters.AddWithValue("$id", itemId);
                cmd.ExecuteNonQuery();
            }
        }

        public void MoveItemToFolder(string itemId, string targetFolderId, int newOrderIndex)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Items SET FolderId = $folderId, OrderIndex = $orderIndex WHERE Id = $id";
                cmd.Parameters.AddWithValue("$folderId", targetFolderId);
                cmd.Parameters.AddWithValue("$orderIndex", newOrderIndex);
                cmd.Parameters.AddWithValue("$id", itemId);
                cmd.ExecuteNonQuery();
            }
        }

        public void DeleteItem(string itemId)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "DELETE FROM Items WHERE Id = $id";
                cmd.Parameters.AddWithValue("$id", itemId);
                cmd.ExecuteNonQuery();
            }
        }

        public void CreateOperation(OperationModel op)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = @"
                INSERT INTO Operations (Id, Type, SourcePath, TempPath, DestinationPath, Status, CreatedAt, ErrorMessage)
                VALUES ($id, $type, $src, $temp, $dest, $status, $created, $err);
            ";
                cmd.Parameters.AddWithValue("$id", op.Id);
                cmd.Parameters.AddWithValue("$type", op.Type);
                cmd.Parameters.AddWithValue("$src", (object?)op.SourcePath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$temp", (object?)op.TempPath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$dest", (object?)op.DestinationPath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$status", op.Status.ToString());
                cmd.Parameters.AddWithValue("$created", op.CreatedAt.ToString("o"));
                cmd.Parameters.AddWithValue("$err", (object?)op.ErrorMessage ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }
        }

        public void UpdateOperationStatus(string opId, OperationStatus status, string? error = null)
        {
            lock (_writeLock)
            {
                using var connection = OpenConnection();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "UPDATE Operations SET Status = $status, ErrorMessage = $err WHERE Id = $id";
                cmd.Parameters.AddWithValue("$status", status.ToString());
                cmd.Parameters.AddWithValue("$err", (object?)error ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$id", opId);
                cmd.ExecuteNonQuery();
            }
        }

        public List<OperationModel> GetPendingOperations()
        {
            var list = new List<OperationModel>();
            using var connection = OpenConnection();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Id, Type, SourcePath, TempPath, DestinationPath, Status, CreatedAt, ErrorMessage FROM Operations WHERE Status IN ('Pending', 'InProgress')";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new OperationModel
                {
                    Id = reader.GetString(0),
                    Type = reader.GetString(1),
                    SourcePath = reader.IsDBNull(2) ? null : reader.GetString(2),
                    TempPath = reader.IsDBNull(3) ? null : reader.GetString(3),
                    DestinationPath = reader.IsDBNull(4) ? null : reader.GetString(4),
                    Status = Enum.TryParse<OperationStatus>(reader.GetString(5), out var st) ? st : OperationStatus.Pending,
                    CreatedAt = DateTime.TryParse(reader.GetString(6), out var dt) ? dt : DateTime.UtcNow,
                    ErrorMessage = reader.IsDBNull(7) ? null : reader.GetString(7)
                });
            }
            return list;
        }

        public void BackupTo(string destDbPath)
        {
            lock (_writeLock)
            {
                var destBuilder = new SqliteConnectionStringBuilder
                {
                    DataSource = destDbPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    DefaultTimeout = 5
                };
                using var source = OpenConnection();
                using var destination = new SqliteConnection(destBuilder.ConnectionString);
                destination.Open();
                source.BackupDatabase(destination);
            }
        }
    }
}
