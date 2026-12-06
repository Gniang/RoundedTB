using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RoundedTB
{
    public enum LogLevel
    {
        Debug = 0,
        Info = 1,
        Warn = 2,
        Error = 3,
        Off = 4,
    }

    /// <summary>
    /// Writes rtb.log in the settings folder.
    ///
    /// The taskbar loop runs every 100ms, so anything logged from it should go through
    /// <see cref="OnChange"/>: a line is written only when the message for its key differs from the
    /// last one, which keeps the log readable and small even when the same state repeats forever.
    ///
    /// The level defaults to Info and can be lowered or raised with the ROUNDEDTB_LOG_LEVEL
    /// environment variable (Debug, Info, Warn, Error, Off). It is deliberately not a setting in
    /// rtb.json, so turning on verbose logging can never break or overwrite a user's config.
    ///
    /// The previous two sessions are kept as rtb.1.log and rtb.2.log, and a session that grows past
    /// <see cref="MaxFileBytes"/> is rotated the same way.
    /// </summary>
    public static class Logger
    {
        public const string LevelEnvironmentVariable = "ROUNDEDTB_LOG_LEVEL";
        private const long MaxFileBytes = 1024 * 1024;
        private const int KeptOldFiles = 2;

        private static readonly object sync = new object();
        private static readonly Dictionary<string, string> lastMessageByKey = new Dictionary<string, string>();
        private static string logPath;

        public static LogLevel MinLevel { get; private set; } = LogLevel.Info;

        /// <summary>Where <see cref="MinLevel"/> came from, for the log header and the diagnostics file.</summary>
        public static string LevelSource { get; private set; } = "default";

        public static string LogPath => logPath;

        public static void Init(string path)
        {
            lock (sync)
            {
                logPath = path;
                ReadLevelFromEnvironment();
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    if (File.Exists(path) && new FileInfo(path).Length > 0)
                    {
                        Rotate();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to prepare the log file: {ex.Message}");
                }
            }
            Write(LogLevel.Info, $"Log level {MinLevel} ({LevelSource})", force: true);
        }

        public static void Debug(string message) => Write(LogLevel.Debug, message);
        public static void Info(string message) => Write(LogLevel.Info, message);
        public static void Warn(string message) => Write(LogLevel.Warn, message);
        public static void Error(string message) => Write(LogLevel.Error, message);

        /// <summary>
        /// Logs <paramref name="message"/> only if it differs from the last message logged under
        /// <paramref name="key"/>. Use it for state the taskbar loop re-evaluates every tick.
        /// </summary>
        public static void OnChange(string key, LogLevel level, string message)
        {
            lock (sync)
            {
                if (lastMessageByKey.TryGetValue(key, out string last) && last == message)
                {
                    return;
                }
                lastMessageByKey[key] = message;
            }
            Write(level, message);
        }

        /// <summary>The last <paramref name="count"/> lines of the current log file.</summary>
        public static IReadOnlyList<string> Tail(int count)
        {
            lock (sync)
            {
                if (logPath == null || !File.Exists(logPath))
                {
                    return Array.Empty<string>();
                }
                try
                {
                    using FileStream stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using StreamReader reader = new StreamReader(stream, Encoding.UTF8);
                    Queue<string> lines = new Queue<string>(count);
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (lines.Count == count)
                        {
                            lines.Dequeue();
                        }
                        lines.Enqueue(line);
                    }
                    return lines.ToList();
                }
                catch (Exception ex)
                {
                    return new[] { $"(could not read the log: {ex.Message})" };
                }
            }
        }

        private static void Write(LogLevel level, string message, bool force = false)
        {
            if (!force && (level < MinLevel || MinLevel == LogLevel.Off))
            {
                return;
            }
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
            System.Diagnostics.Debug.WriteLine(line);

            lock (sync)
            {
                if (logPath == null || MinLevel == LogLevel.Off)
                {
                    return;
                }
                try
                {
                    if (File.Exists(logPath) && new FileInfo(logPath).Length > MaxFileBytes)
                    {
                        Rotate();
                    }
                    File.AppendAllText(logPath, line + Environment.NewLine, Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    // Logging must never take the app down.
                    System.Diagnostics.Debug.WriteLine($"Failed to write the log: {ex.Message}");
                }
            }
        }

        /// <summary>rtb.1.log becomes rtb.2.log, rtb.log becomes rtb.1.log. Caller holds the lock.</summary>
        private static void Rotate()
        {
            for (int i = KeptOldFiles; i >= 1; i--)
            {
                string source = i == 1 ? logPath : OldFilePath(i - 1);
                string target = OldFilePath(i);
                if (!File.Exists(source))
                {
                    continue;
                }
                if (File.Exists(target))
                {
                    File.Delete(target);
                }
                File.Move(source, target);
            }
        }

        private static string OldFilePath(int index)
        {
            return Path.Combine(Path.GetDirectoryName(logPath), $"{Path.GetFileNameWithoutExtension(logPath)}.{index}{Path.GetExtension(logPath)}");
        }

        private static void ReadLevelFromEnvironment()
        {
            string value = Environment.GetEnvironmentVariable(LevelEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(value))
            {
                MinLevel = LogLevel.Info;
                LevelSource = "default";
            }
            else if (Enum.TryParse(value.Trim(), true, out LogLevel parsed) && Enum.IsDefined(typeof(LogLevel), parsed))
            {
                MinLevel = parsed;
                LevelSource = $"{LevelEnvironmentVariable}={value.Trim()}";
            }
            else
            {
                MinLevel = LogLevel.Info;
                LevelSource = $"default; ignored unknown {LevelEnvironmentVariable}={value.Trim()}";
            }
        }
    }
}
