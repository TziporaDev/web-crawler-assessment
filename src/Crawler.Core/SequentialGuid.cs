namespace Crawler.Core;

/// <summary>
/// A GUID that grows with time, in the order that SQL Server sorts <c>uniqueidentifier</c>.
/// <c>Jobs.Id</c> is the clustered key: random GUIDs insert into random places of the index (page splits,
/// a fragmented table), sequential GUIDs always append at the end. This is the same algorithm as EF Core's
/// <c>SequentialGuidValueGenerator</c>; it lives here because the service needs the id before the job is saved
/// (the outbox message contains it).
/// </summary>
public static class SequentialGuid
{
    // Starts from the clock, so ids created after a restart (or by another API instance) are still later.
    private static long _counter = DateTime.UtcNow.Ticks;

    public static Guid Next()
    {
        var bytes = Guid.NewGuid().ToByteArray(); // the first bytes stay random, so ids never collide
        var counter = BitConverter.GetBytes(Interlocked.Increment(ref _counter));
        if (!BitConverter.IsLittleEndian)
        {
            Array.Reverse(counter);
        }

        // SQL Server compares the bytes 10-15 first, then 8-9, then the rest: the counter goes there.
        bytes[8] = counter[1];
        bytes[9] = counter[0];
        bytes[10] = counter[7];
        bytes[11] = counter[6];
        bytes[12] = counter[5];
        bytes[13] = counter[4];
        bytes[14] = counter[3];
        bytes[15] = counter[2];
        return new Guid(bytes);
    }
}
