using Microsoft.Data.Sqlite;
using Mixcut.Core.Models;
using System.Text.Json;

namespace Mixcut.Infrastructure.Persistence;

public class MixTaskRepository
{
    private readonly DatabaseContext _db;

    public MixTaskRepository(DatabaseContext db)
    {
        _db = db;
    }

    public void Upsert(MixTask task)
    {
        lock (_db.SyncRoot)
        {
            using var cmd = _db.Connection.CreateCommand();
            cmd.CommandText = @"
            INSERT INTO MixTasks (TaskId, JobId, Status, FfmpegArgs, OutputPath, RetryCount, ErrorMessage, CreatedAt, StartedAt, CompletedAt)
            VALUES (@id, @jid, @status, @args, @output, @retry, @error, @created, @started, @completed)
            ON CONFLICT(TaskId) DO UPDATE SET
                Status = @status,
                FfmpegArgs = @args,
                OutputPath = @output,
                RetryCount = @retry,
                ErrorMessage = @error,
                StartedAt = @started,
                CompletedAt = @completed
        ";
            cmd.Parameters.AddWithValue("@id", task.TaskId);
            cmd.Parameters.AddWithValue("@jid", task.MixPlan?.PlanId ?? "");
            cmd.Parameters.AddWithValue("@status", task.Status.ToString());
            cmd.Parameters.AddWithValue("@args", JsonSerializer.Serialize(task.FfmpegArgs));
            cmd.Parameters.AddWithValue("@output", task.OutputPath);
            cmd.Parameters.AddWithValue("@retry", task.RetryCount);
            cmd.Parameters.AddWithValue("@error", (object?)task.ErrorMessage ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@created", task.CreatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("@started", (object?)task.StartedAt?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@completed", (object?)task.CompletedAt?.ToString("O") ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }
}
