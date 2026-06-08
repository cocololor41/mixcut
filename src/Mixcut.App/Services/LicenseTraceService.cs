using System.Globalization;
using System.IO;
using License.Managed;
using Mixcut.Infrastructure.Logging;

namespace Mixcut.App.Services;

public sealed class LicenseTraceService
{
    private readonly ILicenseRuntime _runtime;
    private readonly Action<string> _log;
    private readonly Func<string> _traceIdFactory;

    public LicenseTraceService(
        Action<string> log,
        ILicenseRuntime? runtime = null,
        Func<string>? traceIdFactory = null)
    {
        _log = log;
        _runtime = runtime ?? new LicenseManagedRuntime();
        _traceIdFactory = traceIdFactory ?? (() => Guid.NewGuid().ToString("N")[..12]);
        Current = LicenseTraceSnapshot.Unavailable(BuildNativeDllPath(), "Not checked");
    }

    public LicenseTraceSnapshot Current { get; private set; }

    public string NativeDllPath => BuildNativeDllPath();

    public LicenseTraceSnapshot InitializeAndCheck(string? appVersion)
    {
        var traceId = _traceIdFactory();
        var nativePath = BuildNativeDllPath();
        try
        {
            if (!File.Exists(nativePath))
            {
                Current = LicenseTraceSnapshot.Unavailable(nativePath, "Native DLL missing");
                LogSnapshot(traceId, "license.init", "native-probe", Current, null);
            }

            LogSnapshot(traceId, "license.init", "initialize", Current with { NativeDllPath = nativePath }, null);
            _runtime.Initialize(appVersion);
            var result = _runtime.Check();
            Current = LicenseTraceSnapshot.FromResult(result, nativePath);
            LogSnapshot(traceId, "license.check", "startup", Current, null);
        }
        catch (DllNotFoundException ex)
        {
            Current = LicenseTraceSnapshot.Unavailable(nativePath, ex.Message, nameof(DllNotFoundException));
            LogSnapshot(traceId, "license.check", "startup", Current, ex);
        }
        catch (EntryPointNotFoundException ex)
        {
            Current = LicenseTraceSnapshot.Unavailable(nativePath, ex.Message, nameof(EntryPointNotFoundException));
            LogSnapshot(traceId, "license.check", "startup", Current, ex);
        }
        catch (Exception ex)
        {
            Current = LicenseTraceSnapshot.Unavailable(nativePath, ex.Message, ex.GetType().Name);
            LogSnapshot(traceId, "license.check", "startup", Current, ex);
        }

        return Current;
    }

    public LicenseTraceSnapshot ImportLicense(string filePath)
    {
        var traceId = _traceIdFactory();
        try
        {
            var result = _runtime.ImportLicense(filePath);
            Current = LicenseTraceSnapshot.FromResult(result, BuildNativeDllPath());
            LogSnapshot(traceId, "license.import", "import-file", Current, null);
        }
        catch (Exception ex)
        {
            Current = LicenseTraceSnapshot.Unavailable(BuildNativeDllPath(), ex.Message, ex.GetType().Name);
            LogSnapshot(traceId, "license.import", "import-file", Current, ex);
        }

        return Current;
    }

    public string CreateActivationRequest(string outputPath)
    {
        var traceId = _traceIdFactory();
        try
        {
            var result = _runtime.CreateActivationRequest(outputPath);
            var snapshot = Current with { NativeDllPath = BuildNativeDllPath(), Reason = result };
            LogSnapshot(traceId, "license.activation-request", "create", snapshot, null);
            return result;
        }
        catch (Exception ex)
        {
            Current = LicenseTraceSnapshot.Unavailable(BuildNativeDllPath(), ex.Message, ex.GetType().Name);
            LogSnapshot(traceId, "license.activation-request", "create", Current, ex);
            return $"Error: {ex.Message}";
        }
    }

    public void LogSnapshot(string stage)
    {
        LogSnapshot(_traceIdFactory(), "license.snapshot", stage, Current, null);
    }

    public string BuildStatusText()
    {
        var expireText = Current.ExpireAt > 0
            ? DateTimeOffset.FromUnixTimeSeconds(Current.ExpireAt).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : "N/A";
        return $"授权: {Current.EditionName} success={Current.Success} featureMask=0x{Current.FeatureMask:X} expire={expireText} reason={Current.Reason}";
    }

    public static string FormatTraceLine(string traceId, string @event, string stage, LicenseTraceSnapshot snapshot)
    {
        return "[License] "
            + $"traceId={traceId} "
            + $"event={@event} "
            + $"stage={stage} "
            + $"success={snapshot.Success} "
            + $"edition={snapshot.EditionName} "
            + $"featureMask=0x{snapshot.FeatureMask:X} "
            + $"nativeDllPath=\"{Sanitize(snapshot.NativeDllPath)}\" "
            + $"reason=\"{Sanitize(snapshot.Reason)}\" "
            + $"exceptionType=\"{snapshot.ExceptionType ?? string.Empty}\"";
    }

    private void LogSnapshot(string traceId, string @event, string stage, LicenseTraceSnapshot snapshot, Exception? exception)
    {
        var line = FormatTraceLine(traceId, @event, stage, snapshot);
        if (exception != null)
            line += $" exceptionMessage=\"{Sanitize(exception.Message)}\"";
        _log(line);
    }

    private static string BuildNativeDllPath()
    {
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "License.Native.dll");
    }

    private static string Sanitize(string? value)
    {
        return PathPrivacySanitizer.SanitizeText(value ?? string.Empty)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\"", "'", StringComparison.Ordinal);
    }
}

public sealed record LicenseTraceSnapshot(
    bool Success,
    string EditionName,
    byte Edition,
    byte DurationType,
    long ExpireAt,
    ulong FeatureMask,
    string Reason,
    string NativeDllPath,
    string? ExceptionType)
{
    public static LicenseTraceSnapshot FromResult(LicenseCheckResult result, string nativeDllPath)
    {
        return new LicenseTraceSnapshot(
            result.Success,
            result.EditionName,
            (byte)result.Edition,
            (byte)result.DurationType,
            result.ExpireAt,
            result.FeatureMask,
            result.Reason,
            nativeDllPath,
            null);
    }

    public static LicenseTraceSnapshot Unavailable(string nativeDllPath, string reason, string? exceptionType = null)
    {
        return new LicenseTraceSnapshot(
            false,
            "Free",
            (byte)LicenseEdition.Free,
            (byte)LicenseDurationType.None,
            0,
            (ulong)FeatureBits.Basic,
            reason,
            nativeDllPath,
            exceptionType);
    }
}

public interface ILicenseRuntime
{
    void Initialize(string? appVersion);

    LicenseCheckResult Check();

    LicenseCheckResult ImportLicense(string filePath);

    string CreateActivationRequest(string outputPath);
}

internal sealed class LicenseManagedRuntime : ILicenseRuntime
{
    private readonly LicenseChecker _checker = new();

    public void Initialize(string? appVersion)
    {
        _checker.Initialize(appVersion);
    }

    public LicenseCheckResult Check()
    {
        return _checker.Check();
    }

    public LicenseCheckResult ImportLicense(string filePath)
    {
        return _checker.ImportLicense(filePath);
    }

    public string CreateActivationRequest(string outputPath)
    {
        return _checker.CreateActivationRequest(outputPath);
    }
}
