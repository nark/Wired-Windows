using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>Why, in the order they are proposed.</summary>
public enum ReportReason { Spam, Harassment, HateOrViolence, SexualContent, IllegalContent, Other }

/// <summary>What is told of someone, or of what they wrote, to those who look after the server.</summary>
public sealed class ReportDraft : Observable
{
    public const int LongestQuote = 2_000, LongestComment = 1_000;
    private readonly ServerModel server;

    public ReportDraft(ServerModel server, Concerned person)
    {
        (this.server, Person) = (server, person);
        CanHide = server.CanHide(person);
        IsReceived = server.KnowsReports;
    }

    public Concerned Person { get; }
    public string Title => server.Texts.Format("Report_Title", Person.Name);
    public string Quote => Person.Quote;
    public bool HasQuote => Quote.Length > 0;
    public static IReadOnlyList<ReportReason> Reasons { get; } = Enum.GetValues<ReportReason>();
    public string TextOf(ReportReason reason) => server.Texts[$"Report_{reason}"];
    public ReportReason? Reason { get; set { if (Set(ref field, value)) Changed(nameof(CanSend)); } }
    public string Comment { get; set => Set(ref field, value); } = "";

    public bool CanHide { get; }
    public bool AlsoHides { get; set => Set(ref field, value); }

    /// <summary>False when this server does not know reports, or when nobody on it can be given one: there is only copying it.</summary>
    public bool IsReceived { get; private set { if (Set(ref field, value)) { Changed(nameof(Explanation)); Changed(nameof(CanSend)); } } }
    /// <summary>Nobody else than the user would receive it: there is nobody to copy it for either.</summary>
    public bool IsForOneself { get; private set; }
    public string Explanation => server.Texts[IsReceived ? "Report_About" : IsForOneself ? "Report_OnlyYou" : "Report_NotReceived"];
    public bool CanSend => IsReceived && Reason is not null;

    /// <summary>For whoever looks after the server, by another way.</summary>
    public string Copied => string.Join("\n\n", new[]
    {
        Reason is { } reason ? $"{Person.Name} — {TextOf(reason)}" : Person.Name,
        string.Join('\n', Quote.Length == 0 ? [] : Quote.ReplaceLineEndings("\n").Split('\n').Select(line => $"> {line}")),
        Comment.Trim(),
    }.Where(part => part.Length > 0));

    private static string CodeOf(ReportReason reason) => reason switch
    {
        ReportReason.Spam => "spam", ReportReason.Harassment => "harassment", ReportReason.HateOrViolence => "hate_or_violence",
        ReportReason.SexualContent => "sexual_content", ReportReason.IllegalContent => "illegal_content", _ => "other",
    };

    /// <summary><paramref name="then"/> gets null once it is sent, or what went wrong. What was written stays.</summary>
    public void Send(Action<string?> then)
    {
        if (!CanSend || Reason is not { } reason) return;
        var comment = Comment.ReplaceLineEndings("\n").Trim();
        static string? Some(string text) => text.Length > 0 ? text : null;
        server.AskWithCode(new ReportSendCommand(CodeOf(reason), Person.Nick, Person.User, Person.Chat, Person.Thread, Person.Post, Some(Quote), Some(comment.Length > LongestComment ? comment[..LongestComment] : comment), Person.Origin), code =>
        {
            if (code is null) Finish();
            else if (code is "user_not_found" or "unrecognized_message")
            {
                IsForOneself = code == "user_not_found" && server.May("wired.account.user.ban_users");
                IsReceived = false;
            }
            then(code switch
            {
                null => null,
                "user_not_found" or "unrecognized_message" => Explanation,
                "permission_denied" => server.Texts["Report_TooMany"],
                "thread_not_found" or "post_not_found" => server.Texts["Report_Gone"],
                _ => server.Texts[server.IsOnline && code != "not_connected" ? "Report_NotSent" : "Report_Lost"],
            });
        });
    }

    /// <summary>Sent, or closed where nobody receives it: they are hidden when that was asked.</summary>
    public void Finish() { if (AlsoHides && CanHide) server.Hide(Person); }
}

public sealed partial class ServerModel
{
    /// <summary>Whether this server knows what a report is.</summary>
    internal bool KnowsReports => IsOnline && about?.Reports == true;
}
