namespace ZtreamerBot;

/// <summary>A way messages get in and out of the game. Start and Stop are called on the main thread.</summary>
internal interface ITransport
{
    string Name { get; }

    bool IsRunning { get; }

    /// <summary>Starts listening. Returns false with a reason the user can read when it can't.</summary>
    bool Start(out string error);

    void Stop();

    /// <summary>Sends to everyone listening. Returns true when the message went out.</summary>
    bool Send(string json);
}
