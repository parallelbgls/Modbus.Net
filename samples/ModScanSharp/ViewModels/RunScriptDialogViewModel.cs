using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Services;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Run Script 对话框 ViewModel（parity §5）：载入 CSV 脚本、
    ///     解析用例、单步 / 全跑 / 循环执行（循环特性由 <see cref="LoopDialogViewModel" /> 提供），
    ///     结果逐行写日志文件并通过 <see cref="ResultLines" /> 显示。
    ///     <para>时间源可注入（<c>clock</c>）——日志行时间戳在 headless 测试里是确定的。</para>
    /// </summary>
    public partial class RunScriptDialogViewModel : ObservableObject
    {
        private readonly ModScanViewModel? _document;
        private readonly Func<DateTimeOffset> _clock;
        private IReadOnlyList<ScriptCase>? _cases;
        private ScriptRunner? _runner;
        private IReadOnlyList<ScriptCase>? _runnerCases;

        public RunScriptDialogViewModel(ModScanViewModel document, Func<DateTimeOffset>? clock = null)
        {
            ArgumentNullException.ThrowIfNull(document);
            _document = document;
            _clock = clock ?? (() => DateTimeOffset.Now);
        }

        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public RunScriptDialogViewModel()
        {
            _clock = () => DateTimeOffset.Now;
        }

        /// <summary>绑定的文档 VM（未连接时执行步骤会报错）。</summary>
        public ModScanViewModel? Document => _document;

        [ObservableProperty]
        private string _scriptPath = string.Empty;

        [ObservableProperty]
        private string _logPath = string.Empty;

        [ObservableProperty]
        private string _statusText = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        private string _errorText = string.Empty;

        /// <summary>是否有错误提示要显示（空串 = 无错误）。</summary>
        public bool HasError => ErrorText.Length > 0;

        [ObservableProperty]
        private bool _isRunning;

        /// <summary>已载入的用例摘要（对话框列表显示用）。</summary>
        public ObservableCollection<string> CaseLines { get; } = [];

        /// <summary>执行结果日志行（与日志文件内容一致）。</summary>
        public ObservableCollection<string> ResultLines { get; } = [];

        public int CaseCount => _cases?.Count ?? 0;

        public int NextIndex => _runner?.NextIndex ?? 0;

        public bool IsComplete => _runner?.IsComplete ?? false;

        /// <summary>从文件载入脚本；读盘或解析失败时写 <see cref="ErrorText" /> 并返回 false。</summary>
        public bool LoadScript(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                ErrorText = "No script file selected";
                return false;
            }

            ScriptPath = path;
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                ErrorText = ex.Message;
                ClearScript();
                return false;
            }

            return LoadScriptText(text);
        }

        /// <summary>从脚本正文载入（解析失败写 <see cref="ErrorText" />）。</summary>
        public bool LoadScriptText(string text)
        {
            if (!ScriptParser.TryParse(text, out IReadOnlyList<ScriptCase> cases, out string error))
            {
                ErrorText = error;
                ClearScript();
                return false;
            }

            _cases = cases;
            _runner = null;
            _runnerCases = null;
            ErrorText = string.Empty;
            ResultLines.Clear();
            CaseLines.Clear();
            for (int i = 0; i < cases.Count; i++)
            {
                ScriptCase c = cases[i];
                CaseLines.Add($"{i + 1}. {c.Name} (FC{c.FunctionCode} Addr {c.Address} Len {c.Length} [{c.ControlCode}])");
            }

            StatusText = $"{cases.Count} cases loaded";
            OnPropertyChanged(nameof(CaseCount));
            OnPropertyChanged(nameof(NextIndex));
            OnPropertyChanged(nameof(IsComplete));
            return true;
        }

        /// <summary>单步：执行下一条用例；未连接/未载入/已跑完时返回 null。</summary>
        public async Task<ScriptCaseResult?> StepAsync(CancellationToken ct = default)
        {
            ScriptRunner? runner = EnsureRunner();
            if (runner is null) return null;

            IsRunning = true;
            try
            {
                ScriptCaseResult? result = await runner.RunNextAsync(ct);
                RefreshProgress();
                return result;
            }
            finally
            {
                IsRunning = false;
            }
        }

        /// <summary>Run：把游标之后的全部用例跑完。</summary>
        public async Task<IReadOnlyList<ScriptCaseResult>> RunAllAsync(CancellationToken ct = default)
        {
            ScriptRunner? runner = EnsureRunner();
            if (runner is null) return [];

            IsRunning = true;
            try
            {
                IReadOnlyList<ScriptCaseResult> produced = await runner.RunAllAsync(ct);
                RefreshProgress();
                return produced;
            }
            finally
            {
                IsRunning = false;
            }
        }

        /// <summary>Loop：按循环特性对话框的设定重复整份脚本。</summary>
        public async Task<IReadOnlyList<ScriptCaseResult>> RunLoopAsync(
            int iterations, int delayMs = 0, CancellationToken ct = default)
        {
            ScriptRunner? runner = EnsureRunner();
            if (runner is null) return [];

            IsRunning = true;
            try
            {
                IReadOnlyList<ScriptCaseResult> produced = await runner.RunLoopAsync(iterations, delayMs, ct);
                RefreshProgress();
                return produced;
            }
            finally
            {
                IsRunning = false;
            }
        }

        private ScriptRunner? EnsureRunner()
        {
            if (_cases is null)
            {
                ErrorText = "No script loaded";
                return null;
            }

            if (_document is null || !_document.IsConnected)
            {
                ErrorText = "Not connected";
                return null;
            }

            if (_runner is null || !ReferenceEquals(_runnerCases, _cases))
            {
                try
                {
                    _runner = _document.CreateScriptRunner(_cases, AppendLogLine, _clock);
                    _runnerCases = _cases;
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
                {
                    ErrorText = ex.Message;
                    return null;
                }
            }

            ErrorText = string.Empty;
            return _runner;
        }

        private void AppendLogLine(string line)
        {
            ResultLines.Add(line);

            if (string.IsNullOrWhiteSpace(LogPath)) return;

            try
            {
                string? directory = Path.GetDirectoryName(Path.GetFullPath(LogPath));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.AppendAllText(LogPath, line + "\n", new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                ErrorText = ex.Message;
            }
        }

        private void RefreshProgress()
        {
            OnPropertyChanged(nameof(NextIndex));
            OnPropertyChanged(nameof(IsComplete));
            StatusText = _runner is not null && _runner.IsComplete
                ? $"{_runner.NextIndex}/{_cases!.Count} cases executed"
                : $"{NextIndex}/{CaseCount} cases executed";
        }

        private void ClearScript()
        {
            _cases = null;
            _runner = null;
            _runnerCases = null;
            CaseLines.Clear();
            ResultLines.Clear();
            StatusText = string.Empty;
            OnPropertyChanged(nameof(CaseCount));
            OnPropertyChanged(nameof(NextIndex));
            OnPropertyChanged(nameof(IsComplete));
        }
    }

    /// <summary>
    ///     Run Script 的循环特性小对话框 VM（parity §A A6：帮助正文只说「另开对话框定义循环特性」，
    ///     控件表未取证 → 次数 + 间隔为**推断**）。
    /// </summary>
    public partial class LoopDialogViewModel : ObservableObject
    {
        [ObservableProperty]
        private string _loopCountText = "1";

        [ObservableProperty]
        private string _delayText = "0";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        private string _errorText = string.Empty;

        public bool HasError => ErrorText.Length > 0;

        /// <summary>校验循环次数（≥1）与轮间隔（≥0 ms）。</summary>
        public bool TryBuild(out int iterations, out int delayMs)
        {
            iterations = 0;
            delayMs = 0;

            if (!int.TryParse(LoopCountText.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out iterations) || iterations < 1)
            {
                ErrorText = "Invalid loop count";
                return false;
            }

            if (!int.TryParse(DelayText.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out delayMs) || delayMs < 0)
            {
                ErrorText = "Invalid delay";
                return false;
            }

            ErrorText = string.Empty;
            return true;
        }
    }
}
