using Wired.Bridge;

namespace Wired.ViewModels;

public enum ModerationKind { Kick, Disconnect, Ban }

public enum BanLength { Hour, Day, Week, Until, Endless }

/// <summary>When a ban ends: after some time, at a chosen moment, or never.</summary>
/// <param name="Moment">On the clock of this computer, for a chosen moment.</param>
public sealed record BanEnd(BanLength Length, DateTime? Moment = null)
{
    private DateTimeOffset? Chosen(TimeProvider clock) => Moment is not { } moment ? null : new(DateTime.SpecifyKind(moment, DateTimeKind.Unspecified), clock.LocalTimeZone.GetUtcOffset(moment));

    /// <summary>The key of a text, or null.</summary>
    public string? Problem(TimeProvider clock) => Length != BanLength.Until ? null : Chosen(clock) is not { } moment ? "Moderation_NoMoment" : moment <= clock.GetUtcNow().AddMinutes(1) ? "Moderation_Past" : null;

    /// <summary>Null: without end.</summary>
    public long? Time(TimeProvider clock)
    {
        long After(int hours) => clock.GetUtcNow().AddHours(hours).ToUnixTimeMilliseconds();
        return Length switch { BanLength.Hour => After(1), BanLength.Day => After(24), BanLength.Week => After(24 * 7), BanLength.Until => Chosen(clock)?.ToUnixTimeMilliseconds(), _ => null };
    }

    public static implicit operator BanEnd(BanLength length) => new(length);
}

/// <summary>What someone in charge is about to do to a person: who, where, what follows, then the reason.</summary>
public sealed class ModerationAct(ServerModel server, PersonModel person, ChatModel? chat, ModerationKind kind)
{
    public const int LongestReason = 500;

    // As shown when it was asked: the number of someone who leaves goes to another.
    private readonly uint user = person.Id;
    private readonly string nick = person.Nick, name = person.Name;

    public ModerationKind Kind => kind;
    public bool HasLength => kind == ModerationKind.Ban;
    public string Title => server.Texts.Format($"Moderation_{kind}", name);
    public string Button => server.Texts[$"Moderation_{kind}Button"];
    public string Explanation => kind == ModerationKind.Kick ? server.Texts.Format(person.IsFromElsewhere ? "Moderation_KickAwayText" : "Moderation_KickText", name, chat?.Name ?? "")
        : person.IsFromElsewhere ? server.Texts.Format("Moderation_BanAwayText", name, server.Name) : server.Texts.Format($"Moderation_{kind}Text", nick, server.Name);

    public void Do(string reason, BanEnd until, Action<string?> then)
    {
        if (kind == ModerationKind.Ban && until.Problem(server.Clock) is { } problem) { then(server.Texts[problem]); return; }
        var said = reason.Trim();
        if (said.Length > LongestReason) said = said[..LongestReason];
        var end = until.Time(server.Clock);
        server.Ask(kind switch
        {
            ModerationKind.Kick => new PersonKickCommand(chat?.Id ?? 1, user, nick, said),
            ModerationKind.Disconnect => new PersonDisconnectCommand(user, nick, said),
            _ => new PersonBanCommand(user, nick, said, end),
        }, then);
    }
}

/// <summary>Someone asks the user to join a private chat.</summary>
public sealed class Invitation
{
    private readonly ServerModel server;
    internal Invitation(ServerModel server, ChatInvitationEvent told)
    {
        (this.server, Chat, User, Nick) = (server, told.Chat, told.User, told.Nick);
        Text = server.Texts.Format("Invitation_Text", told.Nick.Length > 0 ? told.Nick : server.Texts["Chat_UnknownPerson"]);
        Accept = new(() => server.Answer(this, isAccepted: true));
        Decline = new(() => server.Answer(this, isAccepted: false));
    }

    internal uint Chat { get; }
    internal uint User { get; }
    internal string Nick { get; }
    public string Text { get; }
    public Command Accept { get; }
    public Command Decline { get; }
}
