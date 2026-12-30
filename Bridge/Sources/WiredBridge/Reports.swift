import Foundation
import WiredSwift

// What someone tells those who look after the server, about a person or what they wrote.

extension Session {
    static let reportReasons: [String: UInt32] = ["other": 0, "spam": 1, "harassment": 2, "hate_or_violence": 3, "sexual_content": 4, "illegal_content": 5]

    /// The server reads by itself what is on its boards. The text goes along all the same: that of another server may be out of its reach.
    func report(_ command: ReportSendCommand, request: UInt64) {
        guard serverKnows("wired.report.send") else { return finish(request, .init(code: "unrecognized_message")) }
        guard let reason = Self.reportReasons[command.reason], !command.nick.isEmpty else { return finish(request, .init(code: "invalid_command")) }
        if let failure = Self.problem(with: command.nick, Bounds.name) { return finish(request, failure) }
        var fields: [String: Any] = ["wired.report.reason": reason, "wired.user.nick": command.nick]
        fields["wired.user.id"] = command.user
        fields["wired.chat.id"] = command.chat
        for (field, id, unknown) in [("wired.board.thread", command.thread, "thread_not_found"), ("wired.board.post", command.post, "post_not_found")] {
            guard let id else { continue }
            guard UUID(uuidString: id) != nil else { return finish(request, .init(code: unknown)) }
            fields[field] = id
        }
        if let quote = command.quote, !quote.isEmpty { fields["wired.report.quote"] = String(quote.prefix(Bounds.reportQuote)) }
        if let comment = command.comment, !comment.isEmpty { fields["wired.report.comment"] = String(comment.prefix(Bounds.reportComment)) }
        if let author = command.author, !author.isEmpty, serverKnows(field: "wired.federation.author") { fields["wired.federation.author"] = author }
        ask("wired.report.send", fields, request: request)
    }
}
