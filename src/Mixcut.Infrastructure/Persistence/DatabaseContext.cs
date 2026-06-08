using Microsoft.Data.Sqlite;

namespace Mixcut.Infrastructure.Persistence;

public class DatabaseContext : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _syncRoot = new();

    public DatabaseContext(string dbPath)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        _connection = new SqliteConnection($"Data Source={dbPath}");
        _connection.Open();
        InitializeSchema();
    }

    public SqliteConnection Connection => _connection;

    public object SyncRoot => _syncRoot;

    private void InitializeSchema()
    {
        lock (_syncRoot)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS MediaAssets (
                Id TEXT PRIMARY KEY,
                Path TEXT NOT NULL,
                FileName TEXT NOT NULL,
                Duration REAL NOT NULL,
                Width INTEGER NOT NULL,
                Height INTEGER NOT NULL,
                Fps REAL NOT NULL,
                VideoCodec TEXT,
                AudioCodec TEXT,
                Bitrate INTEGER,
                HasAudio INTEGER NOT NULL,
                FileSize INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS MediaSegments (
                Id TEXT PRIMARY KEY,
                AssetId TEXT NOT NULL,
                StartTime REAL NOT NULL,
                EndTime REAL NOT NULL,
                Duration REAL NOT NULL,
                QualityScore REAL NOT NULL DEFAULT 0,
                MotionScore REAL NOT NULL DEFAULT 0,
                BrightnessScore REAL NOT NULL DEFAULT 0,
                FingerprintHash TEXT,
                VisualTagsJson TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS BgmAssets (
                Id TEXT PRIMARY KEY,
                FilePath TEXT NOT NULL,
                Duration REAL NOT NULL DEFAULT 0,
                Bpm REAL NOT NULL DEFAULT 0,
                MoodTag TEXT,
                BeatDataPath TEXT,
                AudioFingerprint TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS MixJobs (
                Id TEXT PRIMARY KEY,
                PlanJson TEXT NOT NULL,
                StrategyFingerprint TEXT NOT NULL,
                OutputPath TEXT,
                Status TEXT NOT NULL DEFAULT 'Pending',
                RetryCount INTEGER NOT NULL DEFAULT 0,
                ErrorMessage TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                StartedAt TEXT,
                CompletedAt TEXT
            );

            CREATE TABLE IF NOT EXISTS OutputPlans (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                TargetDuration REAL NOT NULL DEFAULT 0,
                StrategyJson TEXT NOT NULL,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS OutputVideos (
                Id TEXT PRIMARY KEY,
                OutputPlanId TEXT NOT NULL,
                FilePath TEXT NOT NULL,
                Duration REAL NOT NULL DEFAULT 0,
                DedupScore REAL NOT NULL DEFAULT 0,
                RiskLevel TEXT NOT NULL DEFAULT 'Low',
                RenderStatus TEXT NOT NULL DEFAULT 'Pending',
                AuditJson TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS OutputSegmentUsages (
                Id TEXT PRIMARY KEY,
                OutputVideoId TEXT NOT NULL,
                SegmentId TEXT NOT NULL,
                StartInOutput REAL NOT NULL,
                EndInOutput REAL NOT NULL,
                TransitionType TEXT NOT NULL DEFAULT 'cut'
            );

            CREATE TABLE IF NOT EXISTS MixTasks (
                TaskId TEXT PRIMARY KEY,
                JobId TEXT NOT NULL,
                Status TEXT NOT NULL DEFAULT 'Pending',
                FfmpegArgs TEXT,
                OutputPath TEXT,
                RetryCount INTEGER NOT NULL DEFAULT 0,
                ErrorMessage TEXT,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now')),
                StartedAt TEXT,
                CompletedAt TEXT
            );

            CREATE TABLE IF NOT EXISTS StrategyPresets (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                PresetJson TEXT NOT NULL,
                CreatedAt TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS TaskLogs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                TaskId TEXT NOT NULL,
                Level TEXT NOT NULL,
                Message TEXT NOT NULL,
                Timestamp TEXT NOT NULL DEFAULT (datetime('now'))
            );

            CREATE TABLE IF NOT EXISTS UserSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );
        ";
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_syncRoot)
        {
            _connection?.Close();
            _connection?.Dispose();
        }
    }
}
