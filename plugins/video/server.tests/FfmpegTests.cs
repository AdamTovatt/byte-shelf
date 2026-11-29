using System.Reflection;
using ByteShelf.Plugins.Video.Tests.TestUtilities;

namespace ByteShelf.Plugins.Video.Tests
{
    public sealed class FfmpegTests
    {
        /// <summary>The maker and the reader are made with it, so the plugin says it cannot run, which admins see.</summary>
        [Fact]
        public void Locate_APlatformItHasNoneFor_IsNotSupported()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Ffmpeg.Locate(runtime: null, AppContext.BaseDirectory));
        }

        [Fact]
        public void Locate_AFolderWithoutThem_IsNotFound()
        {
            DirectoryInfo empty = Directory.CreateTempSubdirectory("video-tests-");
            try
            {
                Assert.Throws<FileNotFoundException>(() => Ffmpeg.Locate("linux-x64", empty.FullName));
            }
            finally
            {
                empty.Delete();
            }
        }

        [FfmpegFact]
        public void Locate_ThisMachine_IsTheBuildsBesideTheAssembly()
        {
            Ffmpeg ffmpeg = Ffmpeg.Locate();

            string folder = Path.Combine(AppContext.BaseDirectory, "ffmpeg", Ffmpeg.RuntimeOfThisMachine()!);
            Assert.Equal((Path.Combine(folder, "ffmpeg"), Path.Combine(folder, "ffprobe")), (ffmpeg.FfmpegPath, ffmpeg.FfprobePath));
        }

        /// <summary>The zip carries the licence of ffmpeg and of each library it is built with, musl's too, as each asks.</summary>
        [FfmpegTheory]
        [InlineData("GNU GENERAL PUBLIC LICENSE")]
        [InlineData("Copyright (c) 2010, Google Inc.")]
        [InlineData("VideoLAN and dav1d authors")]
        [InlineData("Jean-loup Gailly and Mark Adler")]
        [InlineData("The WebM Project authors")]
        [InlineData("Rich Felker")]
        public void Locate_ThisMachine_HasTheLicenceOfEach(string licence)
        {
            string folder = Path.GetDirectoryName(Ffmpeg.Locate().FfmpegPath)!;

            Assert.Contains(licence, File.ReadAllText(Path.Combine(folder, "LICENSE.txt")));
        }

        /// <summary>What build it is names its source, the asset Ffmpeg.targets pins, as its licence asks.</summary>
        [FfmpegFact]
        public void Locate_ThisMachine_NamesItsSource()
        {
            string folder = Path.GetDirectoryName(Ffmpeg.Locate().FfmpegPath)!;
            string source = typeof(Ffmpeg).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(each => each.Key == "FfmpegSourceAsset").Value!;

            Assert.Contains(source, File.ReadAllText(Path.Combine(folder, "BUILD.txt")));
        }

        /// <summary>The decoders of what people store: the video and sound it comes in, AV1 by dav1d among them.</summary>
        [FfmpegTheory]
        [InlineData("h264")]
        [InlineData("hevc")]
        [InlineData("libdav1d")]
        [InlineData("vp8")]
        [InlineData("vp9")]
        [InlineData("mpeg4")]
        [InlineData("mpeg2video")]
        [InlineData("mjpeg")]
        [InlineData("prores")]
        [InlineData("dvvideo")]
        [InlineData("theora")]
        [InlineData("wmv3")]
        [InlineData("aac")]
        [InlineData("mp3float")]
        [InlineData("opus")]
        [InlineData("vorbis")]
        [InlineData("ac3")]
        [InlineData("flac")]
        [InlineData("pcm_s16le")]
        public async Task Build_HasTheDecoder(string decoder)
        {
            Assert.Contains(decoder, await ListedAsync("-decoders"));
        }

        public static TheoryData<string> Demuxers => [.. Ffmpeg.Containers.Split(',')];

        /// <summary>The demuxer of each container the plugin lets ffmpeg read.</summary>
        [FfmpegTheory]
        [MemberData(nameof(Demuxers))]
        public async Task Build_HasTheDemuxerOf(string container)
        {
            Assert.Contains(container, await ListedAsync("-demuxers"));
        }

        /// <summary>file, without which <see cref="Input_AnyButHttp_IsRefused"/> refuses what was never there to take.</summary>
        [FfmpegTheory]
        [InlineData("http")]
        [InlineData("tcp")]
        [InlineData("file")]
        public async Task Build_HasTheProtocol(string protocol)
        {
            string listed = await TestVideos.Ffmpeg.RunFfprobeAsync(["-hide_banner", "-protocols"]);
            string input = listed[listed.IndexOf("Input:", StringComparison.Ordinal)..listed.IndexOf("Output:", StringComparison.Ordinal)];

            Assert.Contains(protocol, input.Split('\n', StringSplitOptions.TrimEntries));
        }

        /// <summary>How a video is checked by hand: decoded to nothing.</summary>
        [FfmpegFact]
        public async Task RunFfmpegAsync_ToNull_Decodes()
        {
            string file = Path.GetTempFileName();
            try
            {
                await File.WriteAllBytesAsync(file, await TestVideos.StreamingWellAsync());

                await TestVideos.Ffmpeg.RunFfmpegAsync(["-i", file, "-f", "null", "-"]);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [FfmpegFact]
        public async Task RunFfmpegAsync_AnError_Throws()
        {
            await Assert.ThrowsAsync<FfmpegFailedException>(() => TestVideos.Ffmpeg.RunFfmpegAsync(["-i", "/nothing/at/all.mp4", "-f", "null", "-"]));
        }

        /// <summary>An input of another protocol, or none, as a file of the machine's.</summary>
        [FfmpegFact]
        public async Task Input_AnyButHttp_IsRefused()
        {
            string file = Path.GetTempFileName();
            try
            {
                await File.WriteAllBytesAsync(file, await TestVideos.StreamingWellAsync());

                await Assert.ThrowsAsync<FfmpegFailedException>(() => TestVideos.Ffmpeg.RunFfprobeAsync([.. Ffmpeg.Input("file:" + file, VideoSource.SeekingRequestBytes)]));
                await Assert.ThrowsAsync<FfmpegFailedException>(() => TestVideos.Ffmpeg.RunFfprobeAsync([.. Ffmpeg.Input(file, VideoSource.SeekingRequestBytes)]));
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>A video's frames to standard output, which no one reads: ffmpeg ends all the same, of megabytes it was not stopped for.</summary>
        [FfmpegFact]
        public async Task RunFfmpegAsync_WhatItPrints_IsThrownAway()
        {
            Task running = TestVideos.Ffmpeg.RunFfmpegAsync(["-f", "lavfi", "-i", "testsrc2=size=320x240:rate=30:duration=2", "-f", "rawvideo", "-"]);

            await running.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(running.IsCompletedSuccessfully);
        }

        /// <summary>The plugin then cannot run until there is room, as its host takes an IOException of ENOSPC, which says nothing of the contents.</summary>
        [FfmpegFact]
        public async Task RunFfmpegAsync_ADiskThatIsFull_IsAnIOExceptionOfIt()
        {
            IOException full = await Assert.ThrowsAsync<IOException>(() => TestVideos.Ffmpeg.RunFfmpegAsync(["-f", "lavfi", "-i", "testsrc2=size=320x240:rate=30:duration=1", "-f", "rawvideo", "-y", "/dev/full"]));

            Assert.Equal(28, full.HResult);
        }

        [FfmpegFact]
        public async Task RunFfprobeAsync_MoreThanItsMost_Throws()
        {
            string[] arguments = ["-f", "lavfi", "-print_format", "json", "-show_streams", "testsrc2=size=320x240:rate=30:duration=1"];
            int printed = (await TestVideos.Ffmpeg.RunFfprobeAsync(arguments)).Length;

            Assert.Equal(printed, (await TestVideos.Ffmpeg.RunFfprobeAsync(arguments, maxAnswerChars: printed)).Length);
            await Assert.ThrowsAsync<FfmpegFailedException>(() => TestVideos.Ffmpeg.RunFfprobeAsync(arguments, maxAnswerChars: printed - 1));
        }

        /// <summary>The names ffprobe lists of <paramref name="what"/> (-decoders, -demuxers), each of a name of several (mov,mp4) too.</summary>
        private static async Task<HashSet<string>> ListedAsync(string what)
        {
            string listed = await TestVideos.Ffmpeg.RunFfprobeAsync(["-hide_banner", what]);
            IEnumerable<string> rows = listed.Split('\n').SkipWhile(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)).Skip(1);

            return [.. rows.Select(row => row.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(fields => fields.Length > 1).SelectMany(fields => fields[1].Split(','))];
        }
    }
}
