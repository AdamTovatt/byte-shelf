using System.Globalization;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>What Linux says of a process or thread in <c>/proc/&lt;id&gt;/stat</c>, the fields a test reads by name.</summary>
    internal sealed class ProcStat
    {
        // Fields of proc(5) counted from the state, the third, as the name before it may hold spaces.
        private const int StateField = 0;
        private const int ParentField = 1;
        private const int NiceField = 16;

        private readonly string[] _fields;

        private ProcStat(string[] fields)
        {
            _fields = fields;
        }

        /// <summary>One letter: <c>R</c> running, <c>S</c> sleeping, <c>Z</c> ended and not reaped, and so on.</summary>
        public string State => _fields[StateField];

        public int Parent => int.Parse(_fields[ParentField], CultureInfo.InvariantCulture);

        /// <summary>Its nice value: 19 is the lowest priority.</summary>
        public int Nice => int.Parse(_fields[NiceField], CultureInfo.InvariantCulture);

        /// <summary>Of the process <paramref name="processId"/>.</summary>
        /// <exception cref="IOException">There is no such process, or it ended just now.</exception>
        public static ProcStat Of(int processId)
        {
            return In($"/proc/{processId}");
        }

        /// <summary>Of each thread of the process <paramref name="processId"/>, but one that ends while they are read.</summary>
        /// <exception cref="IOException">There is no such process, or it ended just now.</exception>
        public static IReadOnlyList<ProcStat> OfThreads(int processId)
        {
            return OfListedThreads(processId, Directory.EnumerateDirectories($"/proc/{processId}/task").ToList());
        }

        /// <summary>
        /// Of the main thread of the process <paramref name="processId"/>, and of each other thread in <paramref name="listed"/>,
        /// the folders <c>/proc/&lt;pid&gt;/task/&lt;tid&gt;</c> of a listing of it, but one that has ended since: a runtime
        /// ends threads of its own, such as one that compiles, whenever they idle.
        /// </summary>
        /// <exception cref="IOException">There is no such process, or it ended since the listing.</exception>
        public static IReadOnlyList<ProcStat> OfListedThreads(int processId, IEnumerable<string> listed)
        {
            // Never left out: its folder is there until the process is reaped, as a zombie if it ended before the others, so
            // a process that has ended throws here rather than answering fewer threads, or none.
            string main = $"/proc/{processId}/task/{processId}";
            List<ProcStat> threads = [In(main)];
            foreach (string folder in listed.Where(folder => folder != main))
            {
                try
                {
                    threads.Add(In(folder));
                }
                catch (IOException) when (!Directory.Exists(folder))
                {
                    // Gone; or its stat, opened as it ended, answers that there is no such process (ESRCH), once it is gone.
                }
            }

            return threads;
        }

        private static ProcStat In(string folder)
        {
            // "pid (name) state parent group ...", where the name may hold anything.
            string stat = File.ReadAllText(Path.Combine(folder, "stat"));
            return new ProcStat(stat[(stat.LastIndexOf(')') + 2)..].Split(' '));
        }
    }
}
