// AgOpenWeb
// Copyright (C) 2024-2025 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using AgOpenWeb.Models;
using AgOpenWeb.Services.Interfaces;
using AgOpenWeb.Services.Storage;
using System;
using System.IO;
using System.Text.Json;

namespace AgOpenWeb.Services
{
    /// <summary>
    /// Service for managing application settings persistence using JSON
    /// </summary>
    public class SettingsService : ISettingsService
    {
        private const string SettingsFileName = "appsettings.json";
        private readonly string _settingsDirectory;
        private readonly string _settingsFilePath;

        public AppSettings Settings { get; private set; }

        public LoadOutcome LastLoadStatus { get; private set; } = LoadOutcome.Missing;

        public DateTime? RecoveredBackupTime { get; private set; }

        public event EventHandler<AppSettings>? SettingsLoaded;
        public event EventHandler<AppSettings>? SettingsSaved;

        // The settings file is written off the caller's thread (#1245): the page's setting commands save on
        // the host loop, and on an SD card the write and its fsync can take a second, the loop doing nothing
        // else meanwhile (no frames, no commands, AutoSteer off included). The content is serialized on the
        // caller's thread, so the writer never reads Settings; a newer save replaces one still waiting.
        private readonly Fields.FieldFileWriter _writer = new();

        /// <inheritdoc/>
        public bool FlushWrites(TimeSpan timeout) => _writer.Flush(timeout);

        // Whether the last write of the file failed: set by the writer's thread, read once its queue is done (fork only).
        private volatile bool _lastWriteFailed;

        /// <inheritdoc/>
        public event Action<string>? NotSaved
        {
            add
            {
                string? waiting;
                lock (_tellLock) { _notSaved += value; waiting = _lastWriteFailed ? _notTold : null; _notTold = null; }
                if (waiting != null) value?.Invoke(waiting);
            }
            remove { lock (_tellLock) _notSaved -= value; }
        }

        // The first save comes as the profiles load, before anyone listens: refused then, it was never told, nor any after it
        // (told once until a save is taken). Kept for the first to listen.
        private readonly object _tellLock = new();
        private Action<string>? _notSaved;
        private string? _notTold;

        private void TellNotSaved(string text)
        {
            Action<string>? told;
            lock (_tellLock) { told = _notSaved; if (told == null) _notTold = text; }
            told?.Invoke(text);
        }

        /// <inheritdoc/>
        public bool SaveNow(TimeSpan timeout) => Save() && _writer.Flush(timeout) && !_lastWriteFailed;

        /// <summary>How long a load waits for the file when another program holds it.</summary>
        internal TimeSpan HeldWait { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>How long a load waits for the last save to be on the disk.</summary>
        internal TimeSpan PendingWriteWait { get; set; } = TimeSpan.FromSeconds(10);

        public SettingsService() : this(ResolveDefaultDirectory()) { }

        /// <summary>
        /// Test-friendly constructor. Tests should pass an isolated temp
        /// directory so they don't clobber the user's real
        /// <c>~/Documents/AgOpenWeb/appsettings.json</c>.
        /// </summary>
        public SettingsService(string settingsDirectory)
        {
            _settingsDirectory = settingsDirectory;
            _settingsFilePath = Path.Combine(_settingsDirectory, SettingsFileName);

            // Initialize with defaults
            Settings = new AppSettings();
        }

        private static string ResolveDefaultDirectory()
        {
            // Single resolver (AGOPENWEB_DATA env override → MyDocuments → …). NEVER the
            // CWD, which on the daemon is the program dir wiped on upgrade. See AppDataRoot.
            return AppDataRoot.Documents;
        }

        public bool Load()
        {
            // The file as last saved. Still being written after that long (the disk held up), it is the one before: what is
            // in use is newer and stays.
            if (!_writer.Flush(PendingWriteWait)) return false;
            // Use same options as Save to match camelCase property names and handle NaN/Infinity.
            // PreferredObjectCreationHandling = Populate ensures that properties missing from
            // the JSON file keep their C# default initializer values (e.g. FieldTextureVisible = true)
            // rather than being reset to CLR defaults (false for bool, 0 for int, etc.).
            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
                PreferredObjectCreationHandling = System.Text.Json.Serialization.JsonObjectCreationHandling.Populate
            };

            // Crash-safe load: a truncated/zero-length primary (the classic
            // power-loss-during-shutdown outcome) transparently recovers from
            // the .bak last-known-good copy instead of silently resetting to
            // defaults. The outcome is recorded so the UI can prompt the user.
            // Held by another program (an antivirus as the computer starts), the file is whole: tried for a while, or its
            // older copy was used and the next save wrote it over the newer one.
            var result = AtomicJsonFile.Read<AppSettings>(_settingsFilePath, options);
            for (var waited = System.Diagnostics.Stopwatch.StartNew(); result.Held && waited.Elapsed < HeldWait;)
                result = AtomicJsonFile.Read<AppSettings>(_settingsFilePath, options);
            LastLoadStatus = result.Outcome;
            RecoveredBackupTime = result.BackupTimestamp;

            if (result.Outcome == LoadOutcome.Missing)
            {
                // First run - use defaults and set up fields directory.
                // (First-run / last-run tracking lives in PersistentAppState.)
                Settings = new AppSettings();
                InitializeFieldsDirectory();
                return false;
            }

            if (result.Loaded && result.Value != null)
            {
                Settings = result.Value;

                // Ensure fields directory is set and points to the current data root.
                // On iOS the app container path can change on reinstall; on the daemon the
                // AGOPENWEB_DATA root governs — either way reinit if the saved path is stale.
                var currentDocuments = AppDataRoot.Documents;
                var needsReinit = string.IsNullOrEmpty(Settings.FieldsDirectory) ||
                                  !Directory.Exists(Settings.FieldsDirectory);

                // Also reinit if the saved path is not under the current data root.
                if (!needsReinit && !string.IsNullOrEmpty(currentDocuments) &&
                    !Settings.FieldsDirectory.StartsWith(currentDocuments, StringComparison.OrdinalIgnoreCase))
                {
                    needsReinit = true;
                }

                if (needsReinit)
                {
                    InitializeFieldsDirectory();
                }

                SettingsLoaded?.Invoke(this, Settings);
                return true;
            }

            // CorruptNoBackup: the file existed but neither it nor a backup was
            // usable. Fall back to defaults (not a fresh install) and let the UI
            // inform the user via LastLoadStatus.
            Settings = new AppSettings();
            InitializeFieldsDirectory();
            return false;
        }

        /// <summary>
        /// Initialize fields directory to default location
        /// </summary>
        private void InitializeFieldsDirectory()
        {
            // Default to <data root>/AgOpenWeb/Fields (honors AGOPENWEB_DATA).
            Settings.FieldsDirectory = Path.Combine(AppDataRoot.Documents, "Fields");

            // Create the directory if it doesn't exist
            if (!Directory.Exists(Settings.FieldsDirectory))
            {
                Directory.CreateDirectory(Settings.FieldsDirectory);
            }
        }

        public bool Save()
        {
            try
            {
                // Ensure directory exists
                if (!Directory.Exists(_settingsDirectory))
                {
                    Directory.CreateDirectory(_settingsDirectory);
                }

                // Serialize with indentation for readability
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
                };

                // Atomic write: scratch file flushed to disk, then promoted over
                // the primary while rolling the prior good copy into .bak. A
                // crash mid-write can never leave a truncated primary. Serialized here, written by the writer.
                var json = AtomicJsonFile.SerializeChecked(_settingsFilePath, Settings, options);
                var path = _settingsFilePath;
                _writer.Write(path, () =>
                {
                    try { AtomicJsonFile.WriteAtomic(path, json); _lastWriteFailed = false; }
                    catch (Exception ex)
                    {
                        bool told = _lastWriteFailed;
                        _lastWriteFailed = true;
                        WriteSaveError(ex);
                        if (!told) TellNotSaved("The settings could not be saved: the disk refused it. They are tried again with the next change");
                    }
                });

                SettingsSaved?.Invoke(this, Settings);
                return true;
            }
            catch (Exception ex)
            {
                WriteSaveError(ex);
                return false;
            }
        }

        // Write error to a debug file for diagnosis
        private void WriteSaveError(Exception ex)
        {
            try
            {
                var errorPath = Path.Combine(_settingsDirectory, "save_error.txt");
                File.WriteAllText(errorPath, $"Path: {_settingsFilePath}\nError: {ex.Message}\n{ex.StackTrace}");
            }
            catch { }
        }

        public void ResetToDefaults()
        {
            Settings = new AppSettings();
            InitializeFieldsDirectory(); // (Drive In looks for the fields near in it, before the next load)
        }

        public string GetSettingsFilePath()
        {
            return _settingsFilePath;
        }
    }
}
