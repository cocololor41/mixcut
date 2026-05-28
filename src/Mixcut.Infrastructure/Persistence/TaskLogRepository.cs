using Microsoft.Data.Sqlite;

namespace Mixcut.Infrastructure.Persistence;

public class TaskLogRepository
{
    private readonly DatabaseContext _db;

    public TaskLogRepository(DatabaseContext db)
    {
        _db = db;
    }

    public void Insert(string taskId, string level, string message)
    {
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = "INSERT INTO TaskLogs (TaskId, Level, Message) VALUES (@tid, @level, @msg)";
        cmd.Parameters.AddWithValue("@tid", taskId);
        cmd.Parameters.AddWithValue("@level", level);
        cmd.Parameters.AddWithValue("@msg", message);
        cmd.ExecuteNonQuery();
    }

    public List<(string TaskId, string Level, string Message, string Timestamp)> GetByTask(string taskId, int limit = 1000)
    {
        var results = new List<(string, string, string, string)>();
        using var cmd = _db.Connection.CreateCommand();
        cmd.CommandText = "SELECT TaskId, Level, Message, Timestamp FROM TaskLogs WHERE TaskId = @tid ORDER BY Id DESC LIMIT @limit";
        cmd.Parameters.AddWithValue("@tid", taskId);
        cmd.Parameters.AddWithValue("@limit", limit);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            results.Add((
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3)
            ));
        }
        return results;
    }
}
