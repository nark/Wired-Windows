import Foundation
import WiredSwift

// What names the user, and what completes a nickname. The rule itself is `Mentions`, in WiredSwift: one for every client.

extension Session {
    /// The one the others see. An account may keep its own, whatever was asked for.
    var nickInUse: String { toldNick ?? account.nick }

    /// Whether what someone else wrote names the user.
    func isNamed(in text: String, by sender: String, among people: [UInt32: WirePerson]) -> Bool {
        let nick = nickInUse
        // The same person, from another computer.
        guard sender.compare(nick, options: [.caseInsensitive, .diacriticInsensitive]) != .orderedSame, Mentions.contains(nick, in: text) else { return false }
        // Only now is it worth asking whether it is a part of a longer nickname, "Jean Paul" for "Jean".
        return Mentions.contains(nick, in: text, others: people.values.map(\.nick))
    }

    /// The same on the boards, where those who are connected are the ones that are known.
    func isNamedOnBoards(in text: String, by sender: String) -> Bool {
        isNamed(in: Self.withoutQuotes(text), by: sender, among: chats.byID[Chats.main]?.people ?? [:])
    }

    /// The answer to a post that names somebody does not name them again.
    static func withoutQuotes(_ text: String) -> String {
        guard text.contains(">") else { return text }
        return text.components(separatedBy: "\n").filter { !$0.trimmingCharacters(in: .whitespaces).hasPrefix(">") }.joined(separator: "\n")
    }
}

extension BridgeQuestion {
    func answer() throws -> Data {
        switch self {
        case .mentionsFind(let asked):
            let places = Mentions.ranges(of: asked.nick, in: asked.text, others: asked.others ?? []).map { WireTextPlace($0, in: asked.text) }
            return try JSONEncoder().encode(WireMentionsAnswer(places: places))
        case .mentionsComplete(let asked):
            return try JSONEncoder().encode(Self.complete(asked))
        case .invitationRead(let asked):
            return try JSONEncoder().encode(WireInvitationAnswer(asked.text))
        }
    }

    /// Without anything to complete, an answer without nicknames.
    private static func complete(_ asked: WireCompletionQuestion) -> WireCompletionAnswer {
        let text = asked.text, nothing = WireCompletionAnswer(nicks: [], start: 0, length: 0)
        guard asked.cursor <= text.utf16.count, let cursor = text.utf16.index(text.startIndex, offsetBy: Int(asked.cursor)).samePosition(in: text.unicodeScalars),
              let found = Mentions.completion(in: text, at: cursor, nicks: asked.nicks, isAsked: asked.asked) else { return nothing }
        let place = WireTextPlace(found.range, in: text)
        var answer = WireCompletionAnswer(nicks: found.nicks, start: place.start, length: place.length)
        if let chosen = asked.chosen, found.nicks.contains(chosen) {
            let (whole, end) = found.applying(chosen, to: text)
            (answer.text, answer.cursor) = (whole, UInt32(clamping: whole.utf16.distance(from: whole.startIndex, to: end)))
        }
        return answer
    }
}

private extension WireTextPlace {
    init(_ range: Range<String.Index>, in text: String) {
        self.init(start: UInt32(clamping: text.utf16.distance(from: text.startIndex, to: range.lowerBound)), length: UInt32(clamping: text.utf16.distance(from: range.lowerBound, to: range.upperBound)))
    }
}
