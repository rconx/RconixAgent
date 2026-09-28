using System;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace RconixAgent.Protocol;

/// <summary>
/// Represents a protocol message formatted as:
/// - 4 bytes: signed 32-bit integer Message ID (Big-Endian network byte order)
/// - 2 bytes: signed 16-bit integer Message Type Code (Big-Endian)
/// - Remaining bytes: Message Payload (UTF-8 JSON or binary data)
/// </summary>
public sealed class AgentMessage
{
    public const int HeaderSize = 6;

    public int MessageId { get; set; }
    public short TypeCode { get; set; }
    public byte[] Payload { get; set; }

    public MessageType Type => (MessageType)TypeCode;

    public AgentMessage(int messageId, short typeCode, byte[]? payload = null)
    {
        MessageId = messageId;
        TypeCode = typeCode;
        Payload = payload ?? Array.Empty<byte>();
    }

    public AgentMessage(int messageId, MessageType type, byte[]? payload = null)
        : this(messageId, (short)type, payload)
    {
    }

    /// <summary>
    /// Serializes this message into raw bytes: [4 bytes ID][2 bytes TypeCode][Payload].
    /// </summary>
    public byte[] ToBytes()
    {
        var buffer = new byte[HeaderSize + Payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(0, 4), MessageId);
        BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(4, 2), TypeCode);
        if (Payload.Length > 0)
        {
            Payload.CopyTo(buffer.AsSpan(HeaderSize));
        }
        return buffer;
    }

    /// <summary>
    /// Deserializes a raw byte array into an AgentMessage.
    /// Also supports little-endian fallback if needed.
    /// </summary>
    public static AgentMessage FromBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
        {
            throw new ArgumentException($"Data is too short to contain a valid header ({data.Length} < {HeaderSize})", nameof(data));
        }

        int messageId = BinaryPrimitives.ReadInt32BigEndian(data[..4]);
        short typeCode = BinaryPrimitives.ReadInt16BigEndian(data.Slice(4, 2));

        byte[] payload;
        if (data.Length > HeaderSize)
        {
            payload = data[HeaderSize..].ToArray();
        }
        else
        {
            payload = Array.Empty<byte>();
        }

        return new AgentMessage(messageId, typeCode, payload);
    }

    /// <summary>
    /// Decodes the payload as a UTF-8 text string.
    /// </summary>
    public string GetPayloadAsString()
    {
        if (Payload.Length == 0) return string.Empty;
        return Encoding.UTF8.GetString(Payload);
    }

    /// <summary>
    /// Deserializes JSON payload into type T.
    /// </summary>
    public T? GetPayloadAsJson<T>(JsonSerializerOptions? options = null)
    {
        if (Payload.Length == 0) return default;
        return JsonSerializer.Deserialize<T>(Payload, options ?? DefaultJsonOptions);
    }

    /// <summary>
    /// Factory method to create an AgentMessage with a JSON payload.
    /// </summary>
    public static AgentMessage CreateJson<T>(int messageId, MessageType type, T data, JsonSerializerOptions? options = null)
    {
        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(data, options ?? DefaultJsonOptions);
        return new AgentMessage(messageId, type, jsonBytes);
    }

    /// <summary>
    /// Factory method to create an AgentMessage with raw binary payload.
    /// </summary>
    public static AgentMessage CreateBinary(int messageId, MessageType type, byte[] rawBytes)
    {
        return new AgentMessage(messageId, type, rawBytes);
    }

    public static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };
}
