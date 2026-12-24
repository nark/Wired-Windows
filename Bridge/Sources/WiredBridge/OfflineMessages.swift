// The messages left for someone who is away: the formats are those of the macOS client,
// Wired-macOS/Wired 3/Connection/OfflineMessageCrypto.swift, which explains what they protect
// from (whoever reads the database of the server) and what they do not (a server that lies).

import Crypto
import Foundation
import WiredSwift

enum OfflineCrypto {
    enum Failure: Error { case invalidKey, invalidMessage, messageTooLong }

    /// One device of a recipient: its X25519 key and, if it published one, its ML-KEM-768 key.
    struct Device { let key: Data; let kemKey: Data? }
    struct Copy { let key: Data; let body: String }

    /// The largest encrypted message a server takes.
    static let maximumBody = 64 * 1024
    static let maximumDevices = 64
    private static let classical: UInt8 = 1, hybrid: UInt8 = 2
    private static let keySize = 32, nonceSize = 12, tagSize = 16

    /// One copy per device. Damaged devices are left out, unless all are.
    static func copies(of text: String, for devices: [Device]) throws -> [Copy] {
        let copies = devices.compactMap { device in (try? seal(text, for: device)).map { Copy(key: device.key, body: $0) } }
        guard !copies.isEmpty else { throw Failure.invalidKey }
        guard copies.allSatisfy({ $0.body.utf8.count <= maximumBody }) else { throw Failure.messageTooLong }
        return copies
    }

    static func seal(_ text: String, for device: Device) throws -> String {
        let recipient = try Curve25519.KeyAgreement.PublicKey(rawRepresentation: device.key)
        let ephemeral = Curve25519.KeyAgreement.PrivateKey()
        let ephemeralKey = ephemeral.publicKey.rawRepresentation
        let secret = try ephemeral.sharedSecretFromKeyAgreement(with: recipient)

        var message = Data()
        let key: SymmetricKey
        if let kemKey = device.kemKey {
            let encapsulated = try WiredMLKEM768.encapsulate(to: kemKey)
            key = hybridKey(secret, encapsulated.sharedSecret, ephemeralKey, encapsulated.ciphertext, recipient: device.key, recipientKEM: kemKey)
            message = Data([hybrid]) + ephemeralKey + encapsulated.ciphertext
        } else {
            key = classicalKey(secret, ephemeralKey)
            message = Data([classical]) + ephemeralKey
        }
        message.append(try ChaChaPoly.seal(Data(text.utf8), using: key).combined)
        return message.base64EncodedString()
    }

    static func open(_ body: String, with pair: OfflineKeys.Pair) throws -> String {
        guard body.utf8.count <= maximumBody * 2, let decoded = Data(base64Encoded: body), let version = decoded.first else { throw Failure.invalidMessage }
        let message = [UInt8](decoded)
        let kemSize = version == hybrid ? WiredMLKEM768.ciphertextSize : 0
        let sealedAt = 1 + keySize + kemSize
        guard version == classical || version == hybrid, message.count >= sealedAt + nonceSize + tagSize else { throw Failure.invalidMessage }

        let ephemeralKey = Data(message[1..<(1 + keySize)])
        let secret = try pair.key.sharedSecretFromKeyAgreement(with: .init(rawRepresentation: ephemeralKey))
        let key: SymmetricKey
        if version == hybrid {
            let ciphertext = Data(message[(1 + keySize)..<sealedAt])
            key = hybridKey(secret, try pair.kemKey.decapsulate(ciphertext), ephemeralKey, ciphertext,
                            recipient: pair.key.publicKey.rawRepresentation, recipientKEM: pair.kemKey.publicKey)
        } else {
            key = classicalKey(secret, ephemeralKey)
        }
        let plain = try ChaChaPoly.open(.init(combined: Data(message[sealedAt...])), using: key)
        guard let text = String(data: plain, encoding: .utf8) else { throw Failure.invalidMessage }
        return text
    }

    private static func classicalKey(_ secret: SharedSecret, _ ephemeralKey: Data) -> SymmetricKey {
        secret.hkdfDerivedSymmetricKey(using: SHA256.self, salt: ephemeralKey, sharedInfo: Data("wired-offline-v1".utf8), outputByteCount: 32)
    }

    private static func hybridKey(_ secret: SharedSecret, _ kemSecret: Data, _ ephemeralKey: Data, _ ciphertext: Data,
                                  recipient: Data, recipientKEM: Data) -> SymmetricKey {
        let material = secret.withUnsafeBytes { Data($0) } + kemSecret
        return HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: material), salt: ephemeralKey + ciphertext,
                                      info: Data("wired-offline-v2".utf8) + recipient + recipientKEM, outputByteCount: 32)
    }
}

/// The private keys of the messages left while the user is away, one pair per account and server,
/// sealed with a key that only the program knows.
final class OfflineKeys: @unchecked Sendable {
    struct Pair {
        let key: Curve25519.KeyAgreement.PrivateKey
        let kemKey: WiredMLKEM768.PrivateKey
    }

    enum Failure: Error { case unreadable }

    private let fileURL: URL
    private let storageKey: SymmetricKey

    init(fileURL: URL, storageKey: Data) {
        self.fileURL = fileURL
        self.storageKey = SymmetricKey(data: storageKey)
    }

    /// Fails rather than replace what it cannot read: older messages would be lost for good.
    func loadOrCreate(account: String) throws -> Pair {
        var entries = try load()
        if let sealed = entries[account] { return try unseal(sealed, account: account) }
        let pair = Pair(key: .init(), kemKey: try .init())
        let secret = pair.key.rawRepresentation + pair.kemKey.seedRepresentation
        entries[account] = try ChaChaPoly.seal(secret, using: storageKey, authenticating: Data(account.utf8)).combined.base64EncodedString()
        let folder = fileURL.deletingLastPathComponent().path
        if !FileManager.default.fileExists(atPath: folder) { try PrivateFile.createDirectory(atPath: folder) }
        try PrivateFile.replace(JSONEncoder().encode(entries), atPath: fileURL.path)
        return pair
    }

    /// nil when the message is not for the keys of this account, or is damaged.
    func open(_ body: String, account: String) -> String? {
        guard let sealed = try? load()[account], let pair = try? unseal(sealed, account: account) else { return nil }
        return try? OfflineCrypto.open(body, with: pair)
    }

    private func load() throws -> [String: String] {
        guard FileManager.default.fileExists(atPath: fileURL.path) else { return [:] }
        return try JSONDecoder().decode([String: String].self, from: Data(contentsOf: fileURL))
    }

    private func unseal(_ sealed: String, account: String) throws -> Pair {
        guard let data = Data(base64Encoded: sealed),
              let secret = try? ChaChaPoly.open(.init(combined: data), using: storageKey, authenticating: Data(account.utf8)),
              secret.count == 96 else { throw Failure.unreadable }
        return Pair(key: try .init(rawRepresentation: secret.prefix(32)), kemKey: try .init(seed: Data(secret.suffix(64))))
    }
}
