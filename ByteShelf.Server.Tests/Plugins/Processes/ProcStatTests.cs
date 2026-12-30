using System.Diagnostics;
using ByteShelf.Server.Tests.TestUtilities;

namespace ByteShelf.Server.Tests.Plugins.Processes
{
    /// <summary>What the tests read of processes and threads, which may end while it is read.</summary>
    public sealed class ProcStatTests
    {
        private static readonly TimeSpan RealTimeLimit = TimeSpan.FromSeconds(10);

        [LinuxFact]
        public void OfListedThreads_OneThatEndedAfterTheListing_IsLeftOutOfTheOthers()
        {
            string? ended = null;
            Thread thread = new Thread(() => ended = Path.Combine("/proc", new DirectoryInfo("/proc/thread-self").LinkTarget!));
            thread.Start();
            thread.Join();

            // A thread is gone from /proc only once the system has ended it, a moment after it has returned.
            Assert.True(SpinWait.SpinUntil(() => !Directory.Exists(ended), RealTimeLimit), $"{ended} is still there.");

            // The process's main thread, which is read whatever the listing holds.
            Assert.Single(ProcStat.OfListedThreads(Environment.ProcessId, [ended!]));
        }

        [LinuxFact]
        public void OfListedThreads_OfAProcessThatEndedAfterTheListing_Throws()
        {
            using Process process = Process.Start("sleep", "1000");
            List<string> listed = Directory.EnumerateDirectories($"/proc/{process.Id}/task").ToList();

            process.Kill();
            process.WaitForExit();

            // Rather than answering no thread, of which a test would then check nothing.
            Assert.ThrowsAny<IOException>(() => ProcStat.OfListedThreads(process.Id, listed));
        }
    }
}
