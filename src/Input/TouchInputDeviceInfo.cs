namespace TrackDeck.Input;

public sealed record TouchInputDeviceInfo(
    string FriendlyName,
    string DevicePath,
    long DeviceHandle,
    int DeviceType,
    ushort? UsagePage,
    ushort? Usage,
    int? VendorId,
    int? ProductId)
{
    public string DisplayName => string.IsNullOrWhiteSpace(FriendlyName) ? "<unknown>" : FriendlyName;
}
