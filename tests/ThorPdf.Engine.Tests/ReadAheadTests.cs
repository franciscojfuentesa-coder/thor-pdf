using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

public class ReadAheadTests
{
    [Fact]
    public void ReadsTheSameAsTheFile_AndNeverPastItsEnd()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-lectura-{Guid.NewGuid():N}.bin");
        var random = new Random(4);
        byte[] data = new byte[1_500_123];
        random.NextBytes(data);
        File.WriteAllBytes(path, data);
        try
        {
            using var file = File.OpenHandle(path);
            var ahead = new ReadAhead(file, data.Length);
            Assert.True(ahead.IsFor(file));
            Assert.False(ahead.IsFor(null));
            for (int i = 0; i < 20_000; i++)
            {
                int at = random.Next(data.Length), size = Math.Min(data.Length - at, random.Next(i % 50 == 0 ? 60_000 : 900));
                byte[] read = new byte[size];
                Assert.True(ahead.Read(read, at));
                Assert.True(read.AsSpan().SequenceEqual(data.AsSpan(at, size)));
            }
            Assert.True(ahead.Read(new byte[1], data.Length - 1));
            Assert.False(ahead.Read(new byte[2], data.Length - 1));
            Assert.False(ahead.Read(new byte[1], data.Length));
            Assert.False(ahead.Read(new byte[1], -1));
            // Un archivo más corto de lo que se dijo: falla, no inventa.
            var longer = new ReadAhead(file, data.Length + 100_000);
            Assert.False(longer.Read(new byte[10], data.Length + 50_000));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
