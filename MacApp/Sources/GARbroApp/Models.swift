// GARbro-macOS - Data models mirroring MacEngine JSON-RPC DTOs
// Licensed under GPL-2.0-only (see LICENSE in repository root).

import Foundation
import SwiftUI

/// Property-wrapper alias for SwiftUI.State so SwiftPM builds cleanly with macOS Command Line Tools
/// (where Apple's Xcode-only SwiftUIMacros plugin for the macro overload of @State is absent).
typealias ViewState = SwiftUI.State

func localized(_ key: String) -> String {
    NSLocalizedString(key, comment: "")
}

enum ExtractionScope: Hashable { case selected, filtered, directory }

struct EngineStatus: Codable, Sendable {
    let archiveFormats: Int
    let imageFormats: Int
    let audioFormats: Int
    let scriptFormats: Int
    let writableArchiveFormats: Int
    let writableImageFormats: Int
    let schemeVersion: Int
    let schemeSource: String?
    let schemeLoaded: Bool
    let schemeError: String?
    let imageIOReadTypes: [String]?
    let imageIOWriteTypes: [String]?

    var databaseLabel: String {
        guard schemeLoaded else { return localized("Formats.dat unavailable") }
        let name = "Formats.dat v\(schemeVersion)"
        return schemeSource == "GARbro-Mod" ? "\(name) (GARbro-Mod)" : name
    }

    var totalFormats: Int {
        archiveFormats + imageFormats + audioFormats + scriptFormats
    }
}

struct BreadcrumbItem: Codable, Identifiable, Hashable, Sendable {
    var id: String { "\(depth):\(path)" }
    let label: String
    let path: String
    let isVirtual: Bool
    let depth: Int
}

struct EntryItem: Codable, Identifiable, Hashable, Sendable {
    var id: String { selectionKey ?? name }
    var selectionKey: String? = nil
    // The ordinal shown beside a duplicate name is not part of its filename.
    var fileName: String {
        guard selectionKey != nil else { return displayName }
        return (name.replacingOccurrences(of: "\\", with: "/") as NSString).lastPathComponent
    }
    let name: String
    let displayName: String
    let type: String
    let offset: Int64
    let size: UInt32
    let unpackedSize: UInt32
    let isPacked: Bool
    let isDirectory: Bool
    let extensionName: String

    enum CodingKeys: String, CodingKey {
        case name, selectionKey, displayName, type, offset, size, unpackedSize, isPacked, isDirectory
        case extensionName = "extension"
    }

    var formattedSize: String {
        if isDirectory { return "—" }
        return ByteCountFormatter.string(fromByteCount: Int64(size), countStyle: .file)
    }

    var formattedOffset: String {
        if offset < 0 || isDirectory { return "—" }
        return String(format: "0x%08llX", offset)
    }

    // The parent row belongs only to the browser, never to the archive.
    static let parent = EntryItem(name: "\0parent", displayName: "..", type: "directory",
                                  offset: -1, size: 0, unpackedSize: 0, isPacked: false,
                                  isDirectory: true, extensionName: "")
    var isParent: Bool { id == Self.parent.id }
    // Untyped game assets still need content-based detection by the engine.
    var canConvertMedia: Bool { !isDirectory && type != "script" && type != "archive" }
    func supportsConversion(audio: Bool) -> Bool {
        canConvertMedia && type != (audio ? "image" : "audio")
    }
    var canOpenAsArchive: Bool { !isDirectory && !["image", "audio", "script"].contains(type) }
    var isArchive: Bool { !isDirectory && (type.lowercased() == "archive" || sfSymbol == "archivebox") }

    var sfSymbol: String {
        if isParent { return "arrow.turn.up.left" }
        if isDirectory { return "folder.fill" }
        switch type.lowercased() {
        case "image": return "photo"
        case "audio": return "waveform"
        case "script": return "doc.text"
        case "archive": return "archivebox.fill"
        default:
            let ext = extensionName.lowercased()
            if ["xp3", "zip", "int", "ypf", "npa", "nsa", "sar", "rpa", "arc", "pak", "pac", "pck", "pfs", "dat", "bin", "ald", "afa"].contains(ext) {
                return "archivebox"
            }
            return "doc"
        }
    }

    var typeDisplay: String {
        if isParent { return "" }
        if isDirectory { return localized("Folder") }
        if !type.isEmpty {
            return localized(type.capitalized) + (extensionName.isEmpty ? "" : " (\(extensionName.uppercased()))")
        }
        return extensionName.isEmpty ? localized("File") : extensionName.uppercased()
    }
}

struct DirectoryListing: Codable, Sendable {
    let currentPath: String
    let location: [String]
    let sessionId: String
    let isVirtual: Bool
    let archiveTag: String?
    let archiveDescription: String?
    let breadcrumbs: [BreadcrumbItem]
    let entries: [EntryItem]
}

struct PreviewResult: Codable, Sendable {
    let kind: String // "image" | "audio" | "text" | "binary" | "directory" | "error"
    let name: String
    let formatTag: String?
    let formatDescription: String?
    let size: Int64
    let filePath: String?
    let width: UInt32?
    let height: UInt32?
    let bpp: Int?
    let offsetX: Int?
    let offsetY: Int?
    let pixelFormat: String?
    let sourceFormat: String?
    let sampleRate: UInt32?
    let channels: UInt16?
    let bitsPerSample: UInt16?
    let bitrate: Int?
    let durationSeconds: Double?
    let encoding: String?
    let textContent: String?
    let hexDump: String?
    let truncated: Bool?
    let error: String?
}

extension PreviewResult {
    func contents(hex: Bool) -> String {
        (hex ? hexDump : textContent) ?? ""
    }
}

struct FormatInfo: Codable, Identifiable, Hashable, Sendable {
    var id: String { "\(type):\(tag)" }
    let tag: String
    let description: String
    let type: String
    let canWrite: Bool
    let extensions: [String]
    let signatures: [String]

    var extensionsText: String {
        extensions.joined(separator: ", ")
    }
}

struct SettingInfo: Codable, Identifiable, Hashable, Sendable {
    var id: String { "\(formatTag):\(name)" }
    let formatTag: String
    let name: String
    let text: String?
    let description: String?
    let valueType: String
    var value: String
    let min: Int?
    let max: Int?
    let choices: [String]?
}

struct ParameterOption: Codable, Identifiable, Hashable, Sendable {
    var id: String { "\(label)|\(value)" }
    let value: String
    let label: String
    let detail: String?
}

struct ParameterField: Codable, Identifiable, Hashable, Sendable {
    var id: String { key }
    let key: String
    let label: String
    let description: String?
    let kind: String // "choice" | "text" | "password" | "boolean" | "integer" | "filePath" | "info"
    let defaultValue: String?
    let required: Bool?
    let readOnly: Bool?
    let minValue: Int?
    let maxValue: Int?
    let fileFilter: String?
    let linkedTargetKey: String?
    let enabledWhenEmptyKey: String?
    let options: [ParameterOption]?

    func isEnabled(in values: [String: String]) -> Bool {
        guard let key = enabledWhenEmptyKey else { return true }
        return values[key, default: ""].isEmpty
    }
}

struct ParameterFormDescriptor: Codable, Identifiable, Sendable {
    var id: String { "\(formatTag):\(title ?? "")" }
    let formatTag: String
    let title: String?
    let notice: String?
    let isCreation: Bool
    let fields: [ParameterField]

    func submission(_ values: [String: String]) -> [String: String] {
        var result = values
        for field in fields where !field.isEnabled(in: values) {
            result.removeValue(forKey: field.key)
        }
        return result
    }
}

struct ActiveParameterPrompt: Identifiable, Sendable {
    let id: String // requestId
    let opId: String?
    let form: ParameterFormDescriptor
}

struct ExtractSummary: Codable, Sendable {
    let extracted: Int
    let converted: Int
    let skipped: Int
    let failed: Int
    let canceled: Bool
    let outputDirectory: String
    let errors: [String]
}

struct CreateArchiveResult: Codable, Sendable {
    let outputPath: String
    let count: Int
}

struct ConvertResult: Codable, Sendable {
    let outputPath: String
}

struct ProgressUpdate: Sendable {
    let opId: String
    let current: Int
    let total: Int
    let item: String
    let message: String

    var fraction: Double {
        guard total > 0 else { return 0 }
        return min(1.0, max(0.0, Double(current) / Double(total)))
    }
}

enum EntryTypeFilter: String, CaseIterable, Identifiable {
    case all = "All"
    case image = "Images"
    case audio = "Audio"
    case script = "Scripts"
    case archive = "Archives"

    var id: String { rawValue }
}

enum TextEncodingOption: String, CaseIterable, Identifiable {
    case auto = "auto"
    case shiftJis = "shift-jis"
    case utf8 = "utf-8"
    case utf16le = "utf-16le"
    case gbk = "gbk"
    case big5 = "big5"
    case eucJp = "euc-jp"
    case eucKr = "euc-kr"
    case latin1 = "windows-1252"

    var id: String { rawValue }

    var label: String {
        switch self {
        case .auto: return "Auto (UTF-8 / CP932)"
        case .shiftJis: return "Shift-JIS (CP932)"
        case .utf8: return "UTF-8"
        case .utf16le: return "UTF-16 LE"
        case .gbk: return "GBK (CP936)"
        case .big5: return "Big5 (CP950)"
        case .eucJp: return "EUC-JP"
        case .eucKr: return "EUC-KR (CP949)"
        case .latin1: return "Windows-1252"
        }
    }
}

struct ArchiveSearchHit: Decodable, Identifiable, Sendable {
    let archive, format, name, type: String
    let modifiedUnixMs: Int64
    let index: Int
    let offset: Int64
    let size: UInt32
    var id: String { "\(index):\(archive)" }
}

struct ArchiveSearchResult: Decodable, Sendable {
    let matches: [ArchiveSearchHit]
    let opened, skipped: Int
    let skippedExamples: [String]
    let truncated: Bool
}
