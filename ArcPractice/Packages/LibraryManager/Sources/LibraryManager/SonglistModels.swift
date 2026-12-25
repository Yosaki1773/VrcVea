import Foundation

// MARK: - Lossless JSON Value & 4-Space UTF-8 Serializer

/// Lossless JSON value tree so unknown fields in `songlist` / `packlist` survive round-trips intact.
public enum JSONValue: Equatable, Sendable {
    case null
    case bool(Bool)
    case int(Int)
    case double(Double)
    case string(String)
    case array([JSONValue])
    case object([(String, JSONValue)])

    public static func == (lhs: JSONValue, rhs: JSONValue) -> Bool {
        switch (lhs, rhs) {
        case (.null, .null): return true
        case (.bool(let a), .bool(let b)): return a == b
        case (.int(let a), .int(let b)): return a == b
        case (.double(let a), .double(let b)): return a == b
        case (.string(let a), .string(let b)): return a == b
        case (.array(let a), .array(let b)): return a == b
        case (.object(let a), .object(let b)):
            guard a.count == b.count else { return false }
            for (pairA, pairB) in zip(a, b) {
                if pairA.0 != pairB.0 || pairA.1 != pairB.1 { return false }
            }
            return true
        default:
            return false
        }
    }

    public static func fromFoundation(_ obj: Any) -> JSONValue {
        if obj is NSNull { return .null }
        if let num = obj as? NSNumber {
            if CFGetTypeID(num) == CFBooleanGetTypeID() {
                return .bool(num.boolValue)
            }
            let d = num.doubleValue
            if d.rounded() == d && d >= Double(Int.min) && d <= Double(Int.max) {
                return .int(num.intValue)
            }
            return .double(d)
        }
        if let str = obj as? String { return .string(str) }
        if let arr = obj as? [Any] { return .array(arr.map(fromFoundation)) }
        if let dict = obj as? [String: Any] {
            let pairs = dict.keys.sorted().map { ($0, fromFoundation(dict[$0]!)) }
            return .object(pairs)
        }
        return .null
    }
}

/// Strict UTF-8 (no BOM) + 4-space indentation JSON serializer that never escapes `/`.
public enum FourSpaceJSONSerializer {
    public static func serialize(_ value: JSONValue) -> String {
        var out = ""
        write(value, indentLevel: 0, to: &out)
        out.append("\n")
        return out
    }

    public static func serializeData(_ value: JSONValue) -> Data {
        Data(serialize(value).utf8)
    }

    private static func write(_ value: JSONValue, indentLevel: Int, to out: inout String) {
        switch value {
        case .null:
            out.append("null")
        case .bool(let b):
            out.append(b ? "true" : "false")
        case .int(let i):
            out.append(String(i))
        case .double(let d):
            if d.isFinite {
                let text = String(d)
                out.append(text.hasSuffix(".0") ? String(text.dropLast(2)) : text)
            } else {
                out.append("0")
            }
        case .string(let s):
            out.append("\"")
            for scalar in s.unicodeScalars {
                switch scalar {
                case "\"": out.append("\\\"")
                case "\\": out.append("\\\\")
                case "\u{08}": out.append("\\b")
                case "\u{0C}": out.append("\\f")
                case "\n": out.append("\\n")
                case "\r": out.append("\\r")
                case "\t": out.append("\\t")
                default:
                    if scalar.value < 0x20 {
                        out.append(String(format: "\\u%04x", scalar.value))
                    } else {
                        out.unicodeScalars.append(scalar)
                    }
                }
            }
            out.append("\"")
        case .array(let items):
            if items.isEmpty {
                out.append("[]")
                return
            }
            out.append("[\n")
            let childIndent = String(repeating: "    ", count: indentLevel + 1)
            let closeIndent = String(repeating: "    ", count: indentLevel)
            for (idx, item) in items.enumerated() {
                out.append(childIndent)
                write(item, indentLevel: indentLevel + 1, to: &out)
                if idx + 1 < items.count { out.append(",") }
                out.append("\n")
            }
            out.append(closeIndent)
            out.append("]")
        case .object(let pairs):
            if pairs.isEmpty {
                out.append("{}")
                return
            }
            out.append("{\n")
            let childIndent = String(repeating: "    ", count: indentLevel + 1)
            let closeIndent = String(repeating: "    ", count: indentLevel)
            for (idx, (key, val)) in pairs.enumerated() {
                out.append(childIndent)
                write(.string(key), indentLevel: indentLevel + 1, to: &out)
                out.append(": ")
                write(val, indentLevel: indentLevel + 1, to: &out)
                if idx + 1 < pairs.count { out.append(",") }
                out.append("\n")
            }
            out.append(closeIndent)
            out.append("}")
        }
    }
}

// MARK: - Songlist, Packlist & Category Models

public struct DifficultyEntry: Equatable, Sendable {
    public var ratingClass: Int
    public var chartDesigner: String
    public var jacketDesigner: String
    public var rating: Int
    public var ratingPlus: Bool
    public var extraFields: [(String, JSONValue)]

    public init(
        ratingClass: Int,
        chartDesigner: String = "",
        jacketDesigner: String = "",
        rating: Int = 1,
        ratingPlus: Bool = false,
        extraFields: [(String, JSONValue)] = []
    ) {
        self.ratingClass = ratingClass
        self.chartDesigner = chartDesigner
        self.jacketDesigner = jacketDesigner
        self.rating = rating
        self.ratingPlus = ratingPlus
        self.extraFields = extraFields
    }

    public static func == (lhs: DifficultyEntry, rhs: DifficultyEntry) -> Bool {
        lhs.ratingClass == rhs.ratingClass &&
        lhs.chartDesigner == rhs.chartDesigner &&
        lhs.jacketDesigner == rhs.jacketDesigner &&
        lhs.rating == rhs.rating &&
        lhs.ratingPlus == rhs.ratingPlus &&
        JSONValue.object(lhs.extraFields) == JSONValue.object(rhs.extraFields)
    }

    public func toJSON() -> JSONValue {
        var pairs: [(String, JSONValue)] = [
            ("ratingClass", .int(ratingClass)),
            ("chartDesigner", .string(chartDesigner)),
            ("jacketDesigner", .string(jacketDesigner)),
            ("rating", .int(rating))
        ]
        if ratingPlus {
            pairs.append(("ratingPlus", .bool(true)))
        }
        pairs.append(contentsOf: extraFields)
        return .object(pairs)
    }

    public static func fromDict(_ dict: [String: Any]) -> DifficultyEntry {
        let known: Set<String> = ["ratingClass", "chartDesigner", "jacketDesigner", "rating", "ratingPlus"]
        let extra = dict.keys.filter { !known.contains($0) }.sorted().map { ($0, JSONValue.fromFoundation(dict[$0]!)) }
        return DifficultyEntry(
            ratingClass: (dict["ratingClass"] as? NSNumber)?.intValue ?? 0,
            chartDesigner: (dict["chartDesigner"] as? String) ?? "",
            jacketDesigner: (dict["jacketDesigner"] as? String) ?? "",
            rating: (dict["rating"] as? NSNumber)?.intValue ?? 1,
            ratingPlus: (dict["ratingPlus"] as? Bool) ?? false,
            extraFields: extra
        )
    }
}

public struct SongEntry: Equatable, Identifiable, Sendable {
    public var id: String
    public var titleLocalized: [String: String]
    public var artist: String
    public var bpm: String
    public var bpmBase: Double
    public var set: String
    public var category: String
    public var audioPreview: Int
    public var audioPreviewEnd: Int
    public var side: Int
    public var bg: String
    public var date: Int
    public var version: String
    public var difficulties: [DifficultyEntry]
    public var extraFields: [(String, JSONValue)]

    public init(
        id: String,
        titleLocalized: [String: String],
        artist: String,
        bpm: String = "120",
        bpmBase: Double = 120.0,
        set: String = "base",
        category: String = "default",
        audioPreview: Int = 0,
        audioPreviewEnd: Int = 15000,
        side: Int = 0,
        bg: String = "base_light",
        date: Int = Int(Date().timeIntervalSince1970),
        version: String = "1.0",
        difficulties: [DifficultyEntry] = [],
        extraFields: [(String, JSONValue)] = []
    ) {
        self.id = id
        self.titleLocalized = titleLocalized
        self.artist = artist
        self.bpm = bpm
        self.bpmBase = bpmBase
        self.set = set
        self.category = category
        self.audioPreview = audioPreview
        self.audioPreviewEnd = audioPreviewEnd
        self.side = side
        self.bg = bg
        self.date = date
        self.version = version
        self.difficulties = difficulties
        self.extraFields = extraFields
    }

    public var displayTitle: String {
        titleLocalized["zh-Hans"] ?? titleLocalized["en"] ?? titleLocalized.values.first ?? id
    }

    public static func == (lhs: SongEntry, rhs: SongEntry) -> Bool {
        lhs.id == rhs.id &&
        lhs.titleLocalized == rhs.titleLocalized &&
        lhs.artist == rhs.artist &&
        lhs.bpm == rhs.bpm &&
        lhs.bpmBase == rhs.bpmBase &&
        lhs.set == rhs.set &&
        lhs.category == rhs.category &&
        lhs.audioPreview == rhs.audioPreview &&
        lhs.audioPreviewEnd == rhs.audioPreviewEnd &&
        lhs.side == rhs.side &&
        lhs.bg == rhs.bg &&
        lhs.date == rhs.date &&
        lhs.version == rhs.version &&
        lhs.difficulties == rhs.difficulties &&
        JSONValue.object(lhs.extraFields) == JSONValue.object(rhs.extraFields)
    }

    public func toJSON() -> JSONValue {
        let titlePairs = titleLocalized.keys.sorted().map { ($0, JSONValue.string(titleLocalized[$0] ?? "")) }
        var pairs: [(String, JSONValue)] = [
            ("id", .string(id)),
            ("title_localized", .object(titlePairs)),
            ("artist", .string(artist)),
            ("bpm", .string(bpm)),
            ("bpm_base", .double(bpmBase)),
            ("set", .string(set)),
            ("category", .string(category)),
            ("audioPreview", .int(audioPreview)),
            ("audioPreviewEnd", .int(audioPreviewEnd)),
            ("side", .int(side)),
            ("bg", .string(bg)),
            ("date", .int(date)),
            ("version", .string(version)),
            ("difficulties", .array(difficulties.map { $0.toJSON() }))
        ]
        pairs.append(contentsOf: extraFields)
        return .object(pairs)
    }

    public static func fromDict(_ dict: [String: Any]) -> SongEntry {
        let known: Set<String> = [
            "id", "title_localized", "artist", "bpm", "bpm_base", "set", "category",
            "audioPreview", "audioPreviewEnd", "side", "bg", "date", "version", "difficulties"
        ]
        let extra = dict.keys.filter { !known.contains($0) }.sorted().map { ($0, JSONValue.fromFoundation(dict[$0]!)) }
        let titleDict = (dict["title_localized"] as? [String: String]) ?? ["en": (dict["id"] as? String) ?? "Untitled"]
        let diffsRaw = (dict["difficulties"] as? [[String: Any]]) ?? []
        return SongEntry(
            id: (dict["id"] as? String) ?? UUID().uuidString,
            titleLocalized: titleDict,
            artist: (dict["artist"] as? String) ?? "Unknown",
            bpm: (dict["bpm"] as? String) ?? "120",
            bpmBase: (dict["bpm_base"] as? NSNumber)?.doubleValue ?? 120.0,
            set: (dict["set"] as? String) ?? "base",
            category: (dict["category"] as? String) ?? "default",
            audioPreview: (dict["audioPreview"] as? NSNumber)?.intValue ?? 0,
            audioPreviewEnd: (dict["audioPreviewEnd"] as? NSNumber)?.intValue ?? 15000,
            side: (dict["side"] as? NSNumber)?.intValue ?? 0,
            bg: (dict["bg"] as? String) ?? "base_light",
            date: (dict["date"] as? NSNumber)?.intValue ?? 0,
            version: (dict["version"] as? String) ?? "1.0",
            difficulties: diffsRaw.map(DifficultyEntry.fromDict),
            extraFields: extra
        )
    }
}

public struct PackEntry: Equatable, Identifiable, Sendable {
    public var id: String
    public var nameLocalized: [String: String]
    public var descriptionLocalized: [String: String]
    public var category: String
    public var customCoverFileName: String?
    public var extraFields: [(String, JSONValue)]

    public init(
        id: String,
        nameLocalized: [String: String],
        descriptionLocalized: [String: String] = ["en": ""],
        category: String = "default",
        customCoverFileName: String? = nil,
        extraFields: [(String, JSONValue)] = []
    ) {
        self.id = id
        self.nameLocalized = nameLocalized
        self.descriptionLocalized = descriptionLocalized
        self.category = category
        self.customCoverFileName = customCoverFileName
        self.extraFields = extraFields
    }

    public var displayName: String {
        nameLocalized["zh-Hans"] ?? nameLocalized["en"] ?? nameLocalized.values.first ?? id
    }

    public static func == (lhs: PackEntry, rhs: PackEntry) -> Bool {
        lhs.id == rhs.id &&
        lhs.nameLocalized == rhs.nameLocalized &&
        lhs.descriptionLocalized == rhs.descriptionLocalized &&
        lhs.category == rhs.category &&
        lhs.customCoverFileName == rhs.customCoverFileName &&
        JSONValue.object(lhs.extraFields) == JSONValue.object(rhs.extraFields)
    }

    public func toJSON() -> JSONValue {
        let namePairs = nameLocalized.keys.sorted().map { ($0, JSONValue.string(nameLocalized[$0] ?? "")) }
        let descPairs = descriptionLocalized.keys.sorted().map { ($0, JSONValue.string(descriptionLocalized[$0] ?? "")) }
        var pairs: [(String, JSONValue)] = [
            ("id", .string(id)),
            ("name_localized", .object(namePairs)),
            ("description_localized", .object(descPairs)),
            ("category", .string(category))
        ]
        if let cover = customCoverFileName {
            pairs.append(("custom_cover", .string(cover)))
        }
        pairs.append(contentsOf: extraFields)
        return .object(pairs)
    }

    public static func fromDict(_ dict: [String: Any]) -> PackEntry {
        let known: Set<String> = ["id", "name_localized", "description_localized", "category", "custom_cover"]
        let extra = dict.keys.filter { !known.contains($0) }.sorted().map { ($0, JSONValue.fromFoundation(dict[$0]!)) }
        return PackEntry(
            id: (dict["id"] as? String) ?? UUID().uuidString,
            nameLocalized: (dict["name_localized"] as? [String: String]) ?? ["en": (dict["id"] as? String) ?? "Pack"],
            descriptionLocalized: (dict["description_localized"] as? [String: String]) ?? ["en": ""],
            category: (dict["category"] as? String) ?? "default",
            customCoverFileName: dict["custom_cover"] as? String,
            extraFields: extra
        )
    }
}

public struct CategoryEntry: Equatable, Identifiable, Sendable {
    public var id: String
    public var title: String
    public var sortOrder: Int

    public init(id: String, title: String, sortOrder: Int = 0) {
        self.id = id
        self.title = title
        self.sortOrder = sortOrder
    }

    public func toJSON() -> JSONValue {
        .object([
            ("id", .string(id)),
            ("title", .string(title)),
            ("sortOrder", .int(sortOrder))
        ])
    }

    public static func fromDict(_ dict: [String: Any]) -> CategoryEntry {
        CategoryEntry(
            id: (dict["id"] as? String) ?? UUID().uuidString,
            title: (dict["title"] as? String) ?? "Category",
            sortOrder: (dict["sortOrder"] as? NSNumber)?.intValue ?? 0
        )
    }
}

public struct SonglistDocument: Equatable, Sendable {
    public var songs: [SongEntry]

    public init(songs: [SongEntry] = []) {
        self.songs = songs
    }

    public func serializeFourSpaceUTF8() -> Data {
        let root: JSONValue = .object([
            ("songs", .array(songs.map { $0.toJSON() }))
        ])
        return FourSpaceJSONSerializer.serializeData(root)
    }

    public static func parse(data: Data) throws -> SonglistDocument {
        let raw = try JSONSerialization.jsonObject(with: data, options: [])
        guard let dict = raw as? [String: Any],
              let songsRaw = dict["songs"] as? [[String: Any]] else {
            return SonglistDocument(songs: [])
        }
        return SonglistDocument(songs: songsRaw.map(SongEntry.fromDict))
    }
}

public struct PacklistDocument: Equatable, Sendable {
    public var packs: [PackEntry]
    public var categories: [CategoryEntry]

    public init(packs: [PackEntry] = [], categories: [CategoryEntry] = []) {
        self.packs = packs
        self.categories = categories
    }

    public func serializeFourSpaceUTF8() -> Data {
        let root: JSONValue = .object([
            ("packs", .array(packs.map { $0.toJSON() })),
            ("categories", .array(categories.map { $0.toJSON() }))
        ])
        return FourSpaceJSONSerializer.serializeData(root)
    }

    public static func parse(data: Data) throws -> PacklistDocument {
        let raw = try JSONSerialization.jsonObject(with: data, options: [])
        guard let dict = raw as? [String: Any] else {
            return PacklistDocument()
        }
        let packsRaw = (dict["packs"] as? [[String: Any]]) ?? []
        let catsRaw = (dict["categories"] as? [[String: Any]]) ?? []
        return PacklistDocument(
            packs: packsRaw.map(PackEntry.fromDict),
            categories: catsRaw.map(CategoryEntry.fromDict)
        )
    }
}
