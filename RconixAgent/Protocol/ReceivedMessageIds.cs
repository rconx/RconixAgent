using System;

namespace RconixAgent.Protocol;

/// <summary>
/// Remembers the IDs of the latest received messages, so a message re-sent after its OK was lost is handled once.
/// Not thread-safe: used only by the receive loop.
/// </summary>
internal sealed class ReceivedMessageIds
{
    public const int Window = 256;

    private readonly short[] _ids = new short[Window];
    private int _count;
    private int _next;

    /// <returns>False when the ID is one of the latest received IDs.</returns>
    public bool Add(short id)
    {
        if (Array.IndexOf(_ids, id, 0, _count) >= 0)
        {
            return false;
        }

        _ids[_next] = id;
        _next = (_next + 1) % Window;
        _count = Math.Min(_count + 1, Window);
        return true;
    }

    public void Clear()
    {
        _count = 0;
        _next = 0;
    }
}
