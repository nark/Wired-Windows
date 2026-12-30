import Foundation
import WiredSwift

/// What is accepted from a server, whoever wrote it. Beyond, a text is cut and a list ends.
enum Bounds {
    /// The largest message read: above the 10 MB of a file preview, far below what fills a small computer.
    static let networkMessage: UInt32 = 16 * 1024 * 1024
    static let name = 256
    static let status = 1_024
    static let path = 4_096
    static let text = 64 * 1024
    static let post = 256 * 1024
    static let banner = 1024 * 1024
    static let icon = 128 * 1024
    static let chats = 1_000
    static let peoplePerChat = 5_000
    static let boards = 5_000
    static let threads = 20_000
    static let posts = 10_000
    static let hits = 500
    static let accounts = 20_000
    static let bans = 20_000
    static let logLines = 5_000
    static let acts = 5_000
    /// Of a week, on a server where much happens.
    static let actsOfDays = 20_000
    static let actsAtOnce = 1_000
    static let trackedServers = 5_000
    /// A preview is the file itself, on the connection of the chat.
    static let preview = 10 * 1024 * 1024
    static let files = 100_000
    /// Folders on screen at once: the columns, or those that are unfolded.
    static let watched = 200
    static let attachments = 32
    /// Those of the servers: 16 MB for one file, 8 files and 32 MB for one message.
    static let attachment = 16 * 1024 * 1024
    static let attachmentsSent = 8
    static let attachmentsSentTogether = 32 * 1024 * 1024
    static let attachmentChunk = 256 * 1024
    static let privileges = 500
    static let conversations = 5_000
    static let absent = 5_000
    static let icons = 5_000
    static let reactions = 200
    static let invitations = 20
    static let linkedServers = 1_000
    /// The longest text the library reads as an invitation.
    static let invitation = 8_192
    /// What the server takes of a report.
    static let reportQuote = 2_000
    static let reportComment = 1_000
    /// How many entries of a list go in one event.
    static let batch = 250
    /// Requests without an answer yet, in one session.
    static let requests = 2_000
    static let sessions = 100
    /// What the program itself can send in one command.
    static let command = 1024 * 1024
}

enum Clean {
    /// One line: a name, a status, a path. Without what moves the cursor or turns the reading
    /// direction round, with which a name shows as another ("gpj.exe" as "exe.jpg").
    static func line(_ text: String?, _ limit: Int = Bounds.name) -> String {
        filter(text, limit) { !isControl($0) && !isDirection($0) }
    }

    /// Several lines: a message, a description.
    static func text(_ text: String?, _ limit: Int = Bounds.text) -> String {
        filter(text, limit) { $0 == "\n" || $0 == "\t" || !isControl($0) }
    }

    /// A path goes back to the server as it came, so it is refused rather than changed.
    static func path(_ text: String?) -> String? {
        guard let text, !text.isEmpty, text.utf8.count <= Bounds.path, !text.unicodeScalars.contains("\0") else { return nil }
        return text
    }

    /// The last component of a path of the server, to be shown.
    static func fileName(ofPath path: String) -> String {
        line(path.split(separator: "/").last.map(String.init) ?? path)
    }

    static func isDirection(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.value {
        case 0x200E, 0x200F, 0x061C, 0x202A...0x202E, 0x2066...0x2069: return true
        default: return false
        }
    }

    private static func isControl(_ scalar: Unicode.Scalar) -> Bool {
        scalar.value < 0x20 || (0x7F...0x9F).contains(scalar.value) || scalar.value == 0x2028 || scalar.value == 0x2029
    }

    private static func filter(_ text: String?, _ limit: Int, _ keeps: (Unicode.Scalar) -> Bool) -> String {
        guard let text else { return "" }
        var result = String.UnicodeScalarView()
        var size = 0
        // By scalars and in one pass: thousands of accents on one letter are a single "character".
        for scalar in text.unicodeScalars where keeps(scalar) {
            size += UTF8.width(scalar)
            if size > limit { break }
            result.append(scalar)
        }
        return String(result)
    }
}

extension Date {
    /// Any date a server can send, including one that no calendar holds.
    var milliseconds: Int64 {
        let value = timeIntervalSince1970 * 1000
        guard value.isFinite else { return 0 }
        return Int64(min(max(value, -62_135_596_800_000), 253_402_300_799_000))
    }
}
