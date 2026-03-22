namespace TrackDeck.Core;

public enum ZoneInteractionStage
{
    Touch,
    Click
}

public sealed class ZoneInteractionEventArgs : EventArgs
{
    public required int ZoneId { get; init; }

    public required int ContactId { get; init; }

    public required ZoneInteractionStage Stage { get; init; }

    public required double X { get; init; }

    public required double Y { get; init; }

    public required string TraceId { get; init; }

    public required string SourceDevicePath { get; init; }
}
