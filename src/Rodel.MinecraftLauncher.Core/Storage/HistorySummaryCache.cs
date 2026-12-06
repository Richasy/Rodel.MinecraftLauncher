// Copyright (c) Richasy. All rights reserved.

using Rodel.MinecraftLauncher.Core.Application;
using Rodel.MinecraftLauncher.Core.Launch;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Rodel.MinecraftLauncher.Core.Storage;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SessionIndexDocument))]
[JsonSerializable(typeof(JobIndexDocument))]
internal partial class HistoryIndexJsonContext : JsonSerializerContext;

/// <summary>Shared validation, dead-process memoization and disposable index persistence for history summaries.</summary>
internal static class HistorySummaryCache
{
    private const int MaximumDeadProcesses = 2048;
    private static readonly long FreshnessWindowTicks = TimeSpan.FromSeconds(2).Ticks;
    private static readonly ConcurrentDictionary<(int ProcessId, string StartUtc), byte> DeadProcesses = new();

    internal static bool IsFreshOrFuture(long lastWriteUtcTicks, long nowUtcTicks) =>
        nowUtcTicks - lastWriteUtcTicks < FreshnessWindowTicks;

    internal static string CanonicalDirectoryKey(string directory) =>
        ResourceLease.CanonicalPath(directory).TrimEnd('\\', '/').ToUpperInvariant();

    internal static string IndexFilePath(LauncherPaths paths, string prefix, string canonicalDirectoryKey)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalDirectoryKey)))[..16];
        return Path.Combine(paths.CacheDirectory, "history-index", $"{prefix}-{hash}.json");
    }

    internal static bool IsProcessAlive(int? processId, string? processStartUtc)
    {
        if (processId is not { } pid || pid <= 0 || string.IsNullOrEmpty(processStartUtc))
            return false;
        var key = (pid, processStartUtc);
        if (DeadProcesses.ContainsKey(key))
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!process.HasExited && process.StartTime.ToUniversalTime().ToString("O") == processStartUtc)
                return true;
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        RecordDeadProcess(key);
        return false;
    }

    private static void RecordDeadProcess((int ProcessId, string StartUtc) key)
    {
        if (DeadProcesses.Count >= MaximumDeadProcesses)
            DeadProcesses.Clear();
        DeadProcesses.TryAdd(key, 0);
    }

    internal static T? TryReadIndex<T>(string path, JsonTypeInfo<T> typeInfo)
    {
        if (!File.Exists(path))
            return default;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, typeInfo);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException)
        {
            return default;
        }
    }

    internal static void TryWriteIndex<T>(string path, T document, JsonTypeInfo<T> typeInfo)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 32768))
            {
                JsonSerializer.Serialize(stream, document, typeInfo);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    internal static string? OptionalString(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    internal static int? OptionalInt32(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value) ? value : null;

    internal static long? OptionalInt64(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value) ? value : null;

    internal static double? OptionalDouble(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value) ? value : null;

    internal static bool? OptionalBool(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };

    internal static string? OptionalScalarText(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };

    internal static IReadOnlyList<string>? OptionalStringArray(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
            return null;
        var items = new List<string>(element.GetArrayLength());
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                return null;
            items.Add(item.GetString()!);
        }

        return [.. items];
    }

    internal static JsonNode? CloneNode(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.Object => JsonObject.Create(element.Clone()),
        JsonValueKind.Array => JsonArray.Create(element.Clone()),
        _ => JsonValue.Create(element.Clone()),
    };

    internal static JsonObject? CloneObject(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object ? JsonObject.Create(element.Clone()) : null;
}