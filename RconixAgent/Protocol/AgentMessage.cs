using System;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol;

/// <summary>
/// Represents a protocol message formatted as:
/// - 2 bytes: signed 16-bit integer Message ID (Big-Endian network byte order).
///   Positive IDs are used for agent-initiated messages, negative IDs for server-initiated messages.
/// - 1 byte: Message Type Code
/// - Remaining bytes: Message Payload (UTF-8 JSON or binary data)
/// A response is sent with the same message ID and message type as the request it answers.
/// </summary>
public sealed class AgentMessage
{
    public const int HeaderSize = 3;

    public short MessageId { get; set; }
    public byte TypeCode { get; set; }
    public byte[] Payload { get; set; }

    public MessageType Type => (MessageType)TypeCode;

    public AgentMessage(short messageId, byte typeCode, byte[]? payload = null)
    {
        MessageId = messageId;
        TypeCode = typeCode;
        Payload = payload ?? Array.Empty<byte>();
    }

    public AgentMessage(short messageId, MessageType type, byte[]? payload = null)
        : this(messageId, (byte)type, payload)
    {
    }

    /// <summary>
    /// Serializes this message into raw bytes: [2 bytes ID][1 byte TypeCode][Payload].
    /// </summary>
    public byte[] ToBytes()
    {
        byte[] buffer = new byte[HeaderSize + Payload.Length];
        BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(0, 2), MessageId);
        buffer[2] = TypeCode;
        if (Payload.Length > 0)
        {
            Payload.CopyTo(buffer.AsSpan(HeaderSize));
        }
        return buffer;
    }

    /// <summary>
    /// Deserializes a raw byte array into an AgentMessage.
    /// </summary>
    public static AgentMessage FromBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
        {
            throw new ArgumentException($"Data is too short to contain a valid header ({data.Length} < {HeaderSize})", nameof(data));
        }

        short messageId = BinaryPrimitives.ReadInt16BigEndian(data[..2]);
        byte typeCode = data[2];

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
        if (Payload.Length == 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(Payload);
    }

    /// <summary>
    /// Deserializes JSON payload into type T.
    /// </summary>
    public T? GetPayloadAsJson<T>(JsonSerializerOptions? options = null)
    {
        if (Payload.Length == 0)
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(Payload, options ?? DefaultJsonOptions);
    }

    public T? GetPayloadAsJsonSafe<T>(JsonSerializerOptions? options = null)
    {
        try
        {
            return GetPayloadAsJson<T>(options);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Factory method to create an AgentMessage with a JSON payload.
    /// </summary>
    public static AgentMessage CreateJson<T>(short messageId, MessageType type, T data, JsonSerializerOptions? options = null)
    {
        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(data, options ?? DefaultJsonOptions);
        return new AgentMessage(messageId, type, jsonBytes);
    }

    /// <summary>
    /// Factory method to create an AgentMessage with raw binary payload.
    /// </summary>
    public static AgentMessage CreateBinary(short messageId, MessageType type, byte[] rawBytes)
    {
        return new AgentMessage(messageId, type, rawBytes);
    }

    public static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };
}
