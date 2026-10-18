using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RconixAgent.Protocol.Models;

public sealed class TickStatsInfo
{
    [JsonPropertyName("count")]
    public int Count { get; set; }

    [JsonPropertyName("late")]
    public int Late { get; set; }

    [JsonPropertyName("work_sum_us")]
    public long WorkSumUs { get; set; }

    [JsonPropertyName("work_max_us")]
    public long WorkMaxUs { get; set; }

    [JsonPropertyName("work_histogram")]
    public IReadOnlyList<int> WorkHistogram { get; set; } = new int[10];
}
