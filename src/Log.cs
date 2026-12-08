using System;
using System.IO;

namespace CS2Access
{
    /// <summary>
    /// Log at %LOCALAPPDATA%\CS2 Access\cs2access.log, with the previous two sessions kept.
    /// If that file can't be opened, a file named after the session is used instead.
    /// </summary>
    internal static class Log
    {
        private static StreamWriter writer;
        private static readonly object gate = new object();
        public static string Dir { get; private set; }
        public static string FilePath { get; private set; }

        public static void Init()
        {
            try
            {
                Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CS2 Access");
                Directory.CreateDirectory(Dir);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError("CS2 Access: no log folder: " + e.Message);
                return;
            }
            string file = Path.Combine(Dir, "cs2access.log");
            Try(() => File.Copy(Path.Combine(Dir, "cs2access-previous.log"), Path.Combine(Dir, "cs2access-previous2.log"), true));
            Try(() => File.Copy(file, Path.Combine(Dir, "cs2access-previous.log"), true));
            writer = Open(file) ?? Open(Path.Combine(Dir, "cs2access-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log"));
            if (writer == null) UnityEngine.Debug.LogError("CS2 Access: could not open any log file in " + Dir);
        }

        private static void Try(Action a)
        {
            try { a(); } catch { }
        }

        private static StreamWriter Open(string path)
        {
            try
            {
                var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                FilePath = path;
                return new StreamWriter(fs) { AutoFlush = true };
            }
            catch
            {
                return null;
            }
        }

        public static void Write(string line)
        {
            lock (gate)
            {
                try { writer?.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + line); }
                catch { }
            }
        }
    }
}
