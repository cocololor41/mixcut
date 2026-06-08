using Microsoft.Data.Sqlite;

namespace Mixcut.Infrastructure.Persistence;

/// <summary>
/// 通用键值存储，用 SQLite ON CONFLICT 实现 upsert，简化持久化逻辑。
/// 用于持久化用户偏好：上次打开的视频/音频目录、导出目录、窗口位置等。
/// </summary>
public sealed class UserSettingsRepository
{
    private readonly DatabaseContext _db;

    public UserSettingsRepository(DatabaseContext db)
    {
        _db = db;
    }

    /// <summary>获取字符串值，不存在返回 null</summary>
    public string? Get(string key)
    {
        lock (_db.SyncRoot)
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = "SELECT Value FROM UserSettings WHERE Key = @key";
            cmd.Parameters.AddWithValue("@key", key);
            var result = cmd.ExecuteScalar();
            return result?.ToString();
        }
    }

    /// <summary>设置键值，已存在则更新</summary>
    public void Set(string key, string value)
    {
        lock (_db.SyncRoot)
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO UserSettings (Key, Value) VALUES (@key, @value)
                ON CONFLICT(Key) DO UPDATE SET Value = @value
            ";
            cmd.Parameters.AddWithValue("@key", key);
            cmd.Parameters.AddWithValue("@value", value);
            cmd.ExecuteNonQuery();
        }
    }
}
