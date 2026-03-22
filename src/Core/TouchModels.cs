namespace TrackDeck.Core;

public readonly record struct TouchPointData(int ContactId, double X, double Y);

public readonly record struct TouchFrame(
    DateTimeOffset Timestamp,
    bool IsTouchDown,
    bool IsTouchUp,
    int ContactCount,
    IReadOnlyList<TouchPointData> Contacts,
    string SourceDevicePath,
    string TraceId);
