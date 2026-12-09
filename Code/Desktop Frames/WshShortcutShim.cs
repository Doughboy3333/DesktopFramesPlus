// Replaces the Windows Script Host COM reference with late binding, so the project
// builds with any .NET 8 SDK (including on Linux / CI) and behaves the same on Windows.
using System;

namespace IWshRuntimeLibrary
{
    public interface IWshShortcut
    {
        string TargetPath { get; set; }
        string Arguments { get; set; }
        string WorkingDirectory { get; set; }
        string IconLocation { get; set; }
        string Description { get; set; }
        string Hotkey { get; set; }
        int WindowStyle { get; set; }
        string FullName { get; }
        string RelativePath { set; }
        void Save();
        void Load(string pathLink);
    }

    public class WshShell
    {
        private readonly dynamic _shell;

        public WshShell()
        {
            var t = Type.GetTypeFromProgID("WScript.Shell")
                    ?? throw new PlatformNotSupportedException("WScript.Shell is not available.");
            _shell = Activator.CreateInstance(t)!;
        }

        public object CreateShortcut(string pathLink) => new WshShortcut(_shell.CreateShortcut(pathLink));

        public string ExpandEnvironmentStrings(string src) => (string)_shell.ExpandEnvironmentStrings(src);
    }

    internal sealed class WshShortcut : IWshShortcut
    {
        private readonly dynamic _s;
        public WshShortcut(object comShortcut) { _s = comShortcut; }

        public string TargetPath { get => (string)_s.TargetPath; set => _s.TargetPath = value; }
        public string Arguments { get => (string)_s.Arguments; set => _s.Arguments = value; }
        public string WorkingDirectory { get => (string)_s.WorkingDirectory; set => _s.WorkingDirectory = value; }
        public string IconLocation { get => (string)_s.IconLocation; set => _s.IconLocation = value; }
        public string Description { get => (string)_s.Description; set => _s.Description = value; }
        public string Hotkey { get => (string)_s.Hotkey; set => _s.Hotkey = value; }
        public int WindowStyle { get => (int)_s.WindowStyle; set => _s.WindowStyle = value; }
        public string FullName => (string)_s.FullName;
        public string RelativePath { set => _s.RelativePath = value; }
        public void Save() => _s.Save();
        public void Load(string pathLink) => _s.Load(pathLink);
    }
}
