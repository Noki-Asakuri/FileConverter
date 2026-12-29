// <copyright file="AudioCdTests.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Tests
{
    using System.IO;

    using FileConverter.Engines;

    using Xunit;

    public class AudioCdTests
    {
        [Theory]
        [InlineData(1, true, 0, 13575)] // From 00:02:00 to 03:03:00
        [InlineData(2, true, 13575, 1510)] // From 03:03:00 to 03:23:10
        [InlineData(0, false, 0, 0)]
        [InlineData(3, false, 0, 0)]
        public void TracksAreFoundInTheTableOfContents(int track, bool isFound, int firstSector, int sectorCount)
        {
            byte[] toc = new byte[AudioCd.TocSize];
            toc[2] = 1;
            toc[3] = 2;
            SetPosition(toc, 0, 0, 2, 0);
            SetPosition(toc, 1, 3, 3, 0);
            SetPosition(toc, 2, 3, 23, 10);

            Assert.Equal(isFound, AudioCd.TryFindTrack(toc, track, out int foundSector, out int foundCount));
            Assert.Equal(firstSector, foundSector);
            Assert.Equal(sectorCount, foundCount);
        }

        [Fact]
        public void GapBeforeADataTrackIsNotRead()
        {
            byte[] toc = new byte[AudioCd.TocSize];
            toc[2] = 1;
            toc[3] = 2;
            SetPosition(toc, 0, 0, 2, 0);
            SetPosition(toc, 1, 3, 3, 0);
            toc[4 + 8 + 1] = 0x14; // Data
            SetPosition(toc, 2, 3, 23, 10);

            Assert.True(AudioCd.TryFindTrack(toc, 1, out _, out int sectorCount));
            Assert.Equal(13575 - 11400, sectorCount);
        }

        [Fact]
        public void WavHeaderDescribesTheAudio()
        {
            using MemoryStream stream = new MemoryStream();
            AudioCd.WriteWavHeader(stream, 2 * AudioCd.AudioSectorSize);

            Assert.Equal(
                "524946468412000057415645666D7420100000000100020044AC000010B10200040010006461746160120000",
                System.Convert.ToHexString(stream.ToArray()));
        }

        private static void SetPosition(byte[] toc, int index, byte minutes, byte seconds, byte frames)
        {
            int position = 4 + (index * 8);
            toc[position + 5] = minutes;
            toc[position + 6] = seconds;
            toc[position + 7] = frames;
        }
    }
}
