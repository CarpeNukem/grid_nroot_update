using System;
using System.Collections.Generic;
using System.Text.Json;
using GridNrootUpdate.Stage;

namespace GridNrootUpdate.Tests;

/// <summary>A relay link that connects nowhere: the tests open, feed and drop its sockets by hand.</summary>
internal sealed class FakeLink : IArcadeLink
{
    public bool Enabled { get; set; } = true;

    public List<(string Path, IReadOnlyDictionary<string, string> Query)> Connects { get; } = [];

    public FakeSocket? Last { get; private set; }

    public IArcadeSocket Connect(string path, IReadOnlyDictionary<string, string> query)
    {
        Connects.Add((path, query));
        Last = new FakeSocket();
        return Last;
    }
}

internal sealed class FakeSocket : IArcadeSocket
{
    private readonly Queue<string> inbox = new();

    public ArcadeSocketState State { get; set; } = ArcadeSocketState.Connecting;

    public string? Error { get; private set; }

    public List<string> Sent { get; } = [];

    public bool Disposed { get; private set; }

    /// <summary>Opens it, with the hall's welcome waiting.</summary>
    public void Welcome(string role, string? show = null, string? crew = null, int version = 1)
    {
        State = ArcadeSocketState.Open;
        Push($$"""{"t":"welcome","v":{{version}},"name":"x","role":"{{role}}","show":{{show ?? "null"}}{{(crew is null ? "" : $",\"crew\":{crew}")}}}""");
    }

    public void Push(string message)
        => inbox.Enqueue(message);

    public void Drop(string error)
    {
        Error = error;
        State = ArcadeSocketState.Closed;
    }

    public bool Send(string text)
    {
        if (State != ArcadeSocketState.Open)
            return false;
        Sent.Add(text);
        return true;
    }

    public bool TryReceive(out string text)
        => inbox.TryDequeue(out text!);

    public void Close()
        => Dispose();

    public void Dispose()
    {
        Disposed = true;
        State = ArcadeSocketState.Closed;
    }
}

/// <summary>A stage with two settings, a program and a speed, and a rig that is up, on the stage or not.</summary>
internal sealed class FakeStage : IStageShowHost
{
    public string Program { get; set; } = "Fan";

    public double Speed { get; set; } = 1;

    public bool RigUp { get; set; }

    public bool RigOnStage { get; set; }

    public int Hangs { get; private set; }

    public int TakeDowns { get; private set; }

    public int Applied { get; private set; }

    /// <summary>Whether the last show taken was the one found on arriving.</summary>
    public bool? LastArriving { get; private set; }

    /// <summary>A one-off fired: the next look sends the change without settling.</summary>
    public bool Urgent { get; set; }

    /// <summary>Whether the rig can be hung now: not on a loading screen, inside the house.</summary>
    public bool CanHang { get; set; } = true;

    private bool? choice;

    public string CaptureSettings(bool hung)
        => JsonSerializer.Serialize(new { hung, program = Program, speed = Math.Round(Speed, 3) });

    public bool TakeUrgent()
    {
        var urgent = Urgent;
        Urgent = false;
        return urgent;
    }

    public bool? TakeStageChoice()
    {
        var chosen = choice;
        choice = null;
        return chosen;
    }

    /// <summary>The player's HANG ON THE STAGE.</summary>
    public void ChooseStage()
    {
        HangOnStage();
        if (RigOnStage)
            choice = true;
    }

    /// <summary>The player's TAKE DOWN or LIGHTS DOWN.</summary>
    public void ChooseDown()
    {
        choice = false;
        TakeDown();
    }

    public bool? ApplySettings(JsonElement settings, bool arriving)
    {
        Applied++;
        LastArriving = arriving;
        bool? hung = null;
        foreach (var setting in settings.EnumerateObject())
        {
            switch (setting.Name)
            {
                case "hung" when setting.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    hung = setting.Value.GetBoolean();
                    break;
                case "program" when setting.Value.ValueKind == JsonValueKind.String:
                    Program = setting.Value.GetString()!;
                    break;
                case "speed" when setting.Value.TryGetDouble(out var speed):
                    Speed = Math.Clamp(speed, 0.25, 2);
                    break;
            }
        }

        return hung;
    }

    public string HangOnStage()
    {
        if (!CanHang)
            return "between areas.";
        Hangs++;
        RigUp = RigOnStage = true;
        return "hung.";
    }

    public void TakeDown()
    {
        TakeDowns++;
        RigUp = RigOnStage = false;
    }
}

/// <summary>No jitter: retries land exactly on the schedule.</summary>
internal sealed class NoJitter : Random
{
    public override double NextDouble() => 0;
}
