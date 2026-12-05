using System.Runtime.CompilerServices;

// 自检代码在 App 程序集（程序集名保持 RocoRecorder），需要访问 CaptureLog 与
// SettingsStore.DirectoryOverride 等内部诊断钩子。
[assembly: InternalsVisibleTo("RocoRecorder")]
