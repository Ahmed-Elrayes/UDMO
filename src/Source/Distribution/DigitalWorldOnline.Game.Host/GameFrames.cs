namespace DigitalWorldOnline.Game;

internal sealed class GameFrames
{
    private readonly byte[] pending = new byte[short.MaxValue];
    private int used;
    public GameFrames() { }

    // A receive can hold fragments or several complete frames. Own each
    // packet until its async handler finishes using it.
    public IEnumerable<byte[]> Read(byte[] data, int count)
    {
        int start = 0;
        while (start < count)
        {
            if (used < 2)
            {
                pending[used++] = data[start++];
                if (used < 2) continue;
            }
            int length = pending[0] | (pending[1] << 8);
            if (length < 6 || length > pending.Length)
                throw new InvalidDataException($"Invalid frame size {length}");
            int copy = Math.Min(length - used, count - start);
            Array.Copy(data, start, pending, used, copy);
            used += copy;
            start += copy;
            if (used != length) continue;
            used = 0;
            yield return pending[..length];
        }
    }
}
