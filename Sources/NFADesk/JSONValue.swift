import Foundation

/// A lossless JSON structure for settings, including keys the native editor doesn't know about.
enum JSONValue: Codable, Equatable {
    case object([String: JSONValue]), array([JSONValue]), string(String), number(Decimal), bool(Bool), null

    init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if c.decodeNil() { self = .null }
        else if let x = try? c.decode(Bool.self) { self = .bool(x) }
        else if let x = try? c.decode(String.self) { self = .string(x) }
        else if let x = try? c.decode(Decimal.self) { self = .number(x) }
        else if let x = try? c.decode([String: JSONValue].self) { self = .object(x) }
        else { self = .array(try c.decode([JSONValue].self)) }
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        switch self {
        case .object(let x): try c.encode(x)
        case .array(let x): try c.encode(x)
        case .string(let x): try c.encode(x)
        case .number(let x): try c.encode(x)
        case .bool(let x): try c.encode(x)
        case .null: try c.encodeNil()
        }
    }

    var string: String {
        switch self {
        case .string(let x): return x
        case .number(let x): return NSDecimalNumber(decimal: x).stringValue
        default: return ""
        }
    }
    var array: [JSONValue] { if case .array(let x) = self { return x }; return [] }
    var object: [String: JSONValue] { if case .object(let x) = self { return x }; return [:] }

    func value(at path: String) -> JSONValue? { value(at: path.split(separator: ".").map(String.init)) }
    /// Components also support literal dotted keys, such as the question ID "11.M.1".
    func value(at components: [String]) -> JSONValue? {
        guard let first = components.first else { return self }
        let child: JSONValue?
        switch self {
        case .object(let x): child = x[first]
        case .array(let x):
            guard let i = Int(first), x.indices.contains(i) else { return nil }
            child = x[i]
        default: return nil
        }
        return child?.value(at: Array(components.dropFirst()))
    }

    mutating func set(_ value: JSONValue, at path: String) {
        set(value, at: path.split(separator: ".").map(String.init))
    }
    mutating func set(_ value: JSONValue, at components: [String]) {
        guard let first = components.first else { self = value; return }
        let rest = Array(components.dropFirst())
        // Objects retain numeric keys; a missing container infers arrays from numeric components.
        if case .object(var dict) = self {
            var child = dict[first] ?? .null
            child.set(value, at: rest)
            dict[first] = child
            self = .object(dict)
        } else if let i = Int(first), i >= 0 {
            var items = array
            while items.count <= i { items.append(.null) }
            items[i].set(value, at: rest)
            self = .array(items)
        } else {
            // Invalid array indices must not destroy an existing array.
            if case .array = self { return }
            var child = JSONValue.null
            child.set(value, at: rest)
            self = .object([first: child])
        }
    }

    /// Foundation values accepted by the existing engine transport.
    func foundationObject() throws -> Any {
        try JSONSerialization.jsonObject(with: JSONEncoder().encode(self), options: [.fragmentsAllowed])
    }
}
