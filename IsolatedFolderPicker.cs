using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Ookii.Dialogs.WinForms;

namespace MangaViewer
{
    internal enum IsolatedFolderPickerStatus
    {
        Selected,
        Cancelled,
        Failed
    }

    internal readonly struct IsolatedFolderPickerResult
    {
        public IsolatedFolderPickerStatus Status { get; }
        public string SelectedPath { get; }
        public int ExitCode { get; }
        public string ErrorOutput { get; }

        private IsolatedFolderPickerResult(IsolatedFolderPickerStatus status, string selectedPath, int exitCode, string errorOutput)
        {
            Status = status;
            SelectedPath = selectedPath;
            ExitCode = exitCode;
            ErrorOutput = errorOutput;
        }

        public static IsolatedFolderPickerResult Selected(string selectedPath) =>
            new IsolatedFolderPickerResult(IsolatedFolderPickerStatus.Selected, selectedPath, 0, string.Empty);

        public static IsolatedFolderPickerResult Cancelled(int exitCode = 2) =>
            new IsolatedFolderPickerResult(IsolatedFolderPickerStatus.Cancelled, string.Empty, exitCode, string.Empty);

        public static IsolatedFolderPickerResult Failed(int exitCode, string errorOutput) =>
            new IsolatedFolderPickerResult(IsolatedFolderPickerStatus.Failed, string.Empty, exitCode, errorOutput ?? string.Empty);
    }

    internal static class IsolatedFolderPicker
    {
        internal const string HelperArg = "--pick-folder";

        internal static bool IsHelperMode(string[] args)
        {
            return args.Length > 0 &&
                   string.Equals(args[0], HelperArg, StringComparison.OrdinalIgnoreCase);
        }

        internal static int RunHelper()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string safeDefault = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                bool selected = false;
                string selectedPath = string.Empty;

                if (VistaFolderBrowserDialog.IsVistaFolderDialogSupported)
                {
                    using var vistaDialog = new VistaFolderBrowserDialog
                    {
                        RootFolder = Environment.SpecialFolder.Desktop,
                        SelectedPath = safeDefault
                    };

                    bool? result = vistaDialog.ShowDialog(IntPtr.Zero);
                    if (result == true && !string.IsNullOrEmpty(vistaDialog.SelectedPath))
                    {
                        selected = true;
                        selectedPath = vistaDialog.SelectedPath;
                    }
                }
                else
                {
                    using var fallbackDialog = new FolderBrowserDialog
                    {
                        RootFolder = Environment.SpecialFolder.Desktop,
                        SelectedPath = safeDefault
                    };

                    var result = fallbackDialog.ShowDialog();
                    if (result == DialogResult.OK && !string.IsNullOrEmpty(fallbackDialog.SelectedPath))
                    {
                        selected = true;
                        selectedPath = fallbackDialog.SelectedPath;
                    }
                }

                if (selected)
                {
                    Console.Out.WriteLine(selectedPath);
                    return 0;
                }

                return 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 3;
            }
        }

        internal static IsolatedFolderPickerResult ShowDialog(IWin32Window? owner = null, SettingsManager? settingsManager = null)
        {
            var (settings, _) = (settingsManager ?? new SettingsManager()).LoadWithValidation();
            return ShowDialog(settings.FolderPickerMode, owner, settingsManager);
        }

        internal static IsolatedFolderPickerResult ShowDialog(FolderPickerMode mode, IWin32Window? owner = null, SettingsManager? settingsManager = null)
        {
            return mode == FolderPickerMode.CustomModal
                ? ShowCustomDialog(owner, settingsManager)
                : ShowIsolatedDialog();
        }

        private static IsolatedFolderPickerResult ShowCustomDialog(IWin32Window? owner, SettingsManager? settingsManager = null)
        {
            try
            {
                var (settings, _) = (settingsManager ?? new SettingsManager()).LoadWithValidation();
                string initialPath = settings.LastRootFolder;
                if (string.IsNullOrWhiteSpace(initialPath) || !Directory.Exists(initialPath))
                {
                    initialPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                }

                LogWriter.WriteStartupLog($"[KEY3] custom picker start initial={initialPath}");

                using var dialog = new CustomFolderPickerDialog(initialPath);
                var result = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
                if (result == DialogResult.OK && !string.IsNullOrEmpty(dialog.SelectedPath))
                {
                    LogWriter.WriteStartupLog($"[KEY3] custom picker selected={dialog.SelectedPath}");
                    return IsolatedFolderPickerResult.Selected(dialog.SelectedPath);
                }

                LogWriter.WriteStartupLog("[KEY3] custom picker cancelled");

                return IsolatedFolderPickerResult.Cancelled();
            }
            catch (Exception ex)
            {
                return IsolatedFolderPickerResult.Failed(-1, ex.ToString());
            }
        }

        private static IsolatedFolderPickerResult ShowIsolatedDialog()
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    Arguments = HelperArg,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                };

                using var process = Process.Start(startInfo);
                if (process == null)
                {
                    return IsolatedFolderPickerResult.Failed(-1, "Failed to start helper process.");
                }

                string stdout = process.StandardOutput.ReadToEnd();
                string stderr = process.StandardError.ReadToEnd();
                process.WaitForExit();

                if (process.ExitCode == 0)
                {
                    string selectedPath = stdout.Trim();
                    if (!string.IsNullOrEmpty(selectedPath))
                    {
                        return IsolatedFolderPickerResult.Selected(selectedPath);
                    }

                    return IsolatedFolderPickerResult.Failed(process.ExitCode, "Helper returned success but no selected path.");
                }

                if (process.ExitCode == 2)
                {
                    return IsolatedFolderPickerResult.Cancelled(process.ExitCode);
                }

                return IsolatedFolderPickerResult.Failed(process.ExitCode, stderr.Trim());
            }
            catch (Exception ex)
            {
                return IsolatedFolderPickerResult.Failed(-1, ex.ToString());
            }
        }
    }
}
