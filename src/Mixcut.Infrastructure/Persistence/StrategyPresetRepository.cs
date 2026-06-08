using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Mixcut.Infrastructure.Persistence;

public sealed class StrategyPresetRepository
{
    private readonly DatabaseContext _db;

    public StrategyPresetRepository(DatabaseContext db)
    {
        _db = db;
    }

    public void Upsert(StrategyPresetRecord preset)
    {
        lock (_db.SyncRoot)
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = @"
            INSERT INTO StrategyPresets (Id, Name, PresetJson, CreatedAt)
            VALUES (@id, @name, @json, @createdAt)
            ON CONFLICT(Id) DO UPDATE SET
                Name = @name,
                PresetJson = @json
        ";
            cmd.Parameters.AddWithValue("@id", preset.Id);
            cmd.Parameters.AddWithValue("@name", preset.Name);
            cmd.Parameters.AddWithValue("@json", preset.PresetJson);
            cmd.Parameters.AddWithValue("@createdAt", preset.CreatedAt.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<StrategyPresetRecord> GetAll()
    {
        var presets = new List<StrategyPresetRecord>();
        lock (_db.SyncRoot)
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = "SELECT Id, Name, PresetJson, CreatedAt FROM StrategyPresets ORDER BY CreatedAt DESC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                presets.Add(new StrategyPresetRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    DateTime.TryParse(reader.GetString(3), out var createdAt) ? createdAt : DateTime.Now));
            }
        }

        return presets;
    }

    public void Delete(string presetId)
    {
        lock (_db.SyncRoot)
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = "DELETE FROM StrategyPresets WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", presetId);
            cmd.ExecuteNonQuery();
        }
    }
}

public sealed record StrategyPresetRecord(string Id, string Name, string PresetJson, DateTime CreatedAt);
