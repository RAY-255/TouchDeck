namespace TrackDeck.Interop;

public static class TextSender
{
    public static void Send(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        SendKeys.SendWait(text);
    }
}
