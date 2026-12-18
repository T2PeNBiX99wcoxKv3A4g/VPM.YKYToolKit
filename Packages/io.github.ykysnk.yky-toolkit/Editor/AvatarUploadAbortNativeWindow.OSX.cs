#if UNITY_EDITOR_OSX
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    /// <summary>
    ///     macOS abort window implemented as a native system dialog hosted by /usr/bin/osascript in its own process.
    ///     The separate process stays interactive while Unity's main thread is blocked by the asset bundle build; the
    ///     dialog is closed by terminating the osascript process when the upload finishes or is aborted.
    /// </summary>
    internal static class AvatarUploadAbortNativeWindow
    {
        private static readonly object Sync = new object();
        private static Process? _process;
        private static Thread? _thread;
        private static volatile bool _closeRequested;

        internal static bool IsSupported => true;

        private sealed class StartState
        {
            public readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
            public bool success;
        }

        internal static bool TryStart(
            string title,
            string abortAfterText,
            string abortImmediateText,
            string initialStatus,
            string fallbackTitle,
            string fallbackAbortAfterText,
            string fallbackAbortImmediateText)
        {
            lock (Sync)
            {
                if (_thread != null && _thread.IsAlive) return true;
            }

            _closeRequested = false;
            var startState = new StartState();
            var thread = new Thread(() => ThreadMain(
                title ?? string.Empty,
                abortAfterText ?? string.Empty,
                abortImmediateText ?? string.Empty,
                initialStatus ?? string.Empty,
                startState))
            {
                IsBackground = true,
                Name = "YKY Avatar Upload Abort Dialog (osascript)"
            };
            lock (Sync)
            {
                _thread = thread;
            }
            thread.Start();
            startState.ready.Wait(3000);
            if (startState.success) return true;

            Close();
            return false;
        }

        internal static void Close()
        {
            _closeRequested = true;
            Process? process;
            Thread? thread;
            lock (Sync)
            {
                process = _process;
                thread = _thread;
            }
            try
            {
                if (process != null && !process.HasExited) process.Kill();
            }
            catch (Exception) { }
            if (thread != null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                try { thread.Join(800); }
                catch (Exception) { }
            }
            lock (Sync)
            {
                if (_process == process) _process = null;
                if (_thread == thread) _thread = null;
            }
        }

        private static void ThreadMain(
            string title,
            string abortAfterText,
            string abortImmediateText,
            string initialStatus,
            StartState startState)
        {
            Process? process = null;
            string? scriptPath = null;
            try
            {
                scriptPath = Path.Combine(Path.GetTempPath(),
                    "yky-avatar-upload-abort-" + Guid.NewGuid().ToString("N") + ".applescript");
                var script = BuildScript(title, initialStatus, abortAfterText, abortImmediateText);
                File.WriteAllText(scriptPath, script, new UTF8Encoding(false));

                var startInfo = new ProcessStartInfo
                {
                    FileName = "/usr/bin/osascript",
                    Arguments = "\"" + scriptPath.Replace("\"", "\\\"") + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                process = Process.Start(startInfo);
                if (process == null)
                {
                    startState.ready.Set();
                    return;
                }

                lock (Sync)
                {
                    _process = process;
                }
                startState.success = true;
                startState.ready.Set();

                while (!_closeRequested && AvatarBatchUploadService.IsUploading)
                {
                    if (process.HasExited) break;
                    Thread.Sleep(100);
                }

                if (!process.HasExited)
                {
                    try { process.Kill(); }
                    catch (Exception) { }
                }
                try { process.WaitForExit(500); }
                catch (Exception) { }

                try
                {
                    var output = (process.StandardOutput.ReadToEnd() ?? string.Empty).Trim();
                    if (string.Equals(output, abortImmediateText, StringComparison.Ordinal))
                        AvatarBatchUploadService.RequestAbortFromBackground(true);
                    else if (string.Equals(output, abortAfterText, StringComparison.Ordinal))
                        AvatarBatchUploadService.RequestAbortFromBackground(false);
                }
                catch (Exception) { }
            }
            catch (Exception)
            {
                try { startState.ready.Set(); }
                catch (Exception) { }
            }
            finally
            {
                try { process?.Dispose(); }
                catch (Exception) { }
                try
                {
                    if (!string.IsNullOrEmpty(scriptPath) && File.Exists(scriptPath))
                        File.Delete(scriptPath);
                }
                catch (Exception) { }
                lock (Sync)
                {
                    if (_process == process) _process = null;
                    if (_thread == Thread.CurrentThread) _thread = null;
                }
            }
        }

        private static string BuildScript(string title, string status, string abortAfterText, string abortImmediateText)
        {
            var message = string.IsNullOrWhiteSpace(status) ? "Avatar upload is running." : status;
            return "set abortAfterLabel to \"" + EscapeAppleScript(abortAfterText) + "\"\n" +
                   "set abortImmediateLabel to \"" + EscapeAppleScript(abortImmediateText) + "\"\n" +
                   "display dialog \"" + EscapeAppleScript(message) + "\" with title \"" +
                   EscapeAppleScript(title) + "\" buttons {abortAfterLabel, abortImmediateLabel} default button 1\n" +
                   "return button returned of result\n";
        }

        private static string EscapeAppleScript(string? text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var builder = new StringBuilder(text.Length);
            foreach (var character in text)
            {
                if (character == '\r' || character == '\n') builder.Append(' ');
                else if (character == '\\') builder.Append("\\\\");
                else if (character == '"') builder.Append("\\\"");
                else builder.Append(character);
            }
            return builder.ToString();
        }
    }
}
#endif
