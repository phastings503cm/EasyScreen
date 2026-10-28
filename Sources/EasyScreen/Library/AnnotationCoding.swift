import AppKit

// Annotations are stored as JSON next to each library screenshot so edits stay
// editable after the editor closes. Colors are stored as sRGB hex strings.

extension ObfuscationStyle: Codable {}

extension Obfuscation: Codable {
    private enum CodingKeys: String, CodingKey { case rect, style, strength }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(rect: try c.decode(CGRect.self, forKey: .rect),
                  style: try c.decode(ObfuscationStyle.self, forKey: .style),
                  strength: try c.decode(CGFloat.self, forKey: .strength))
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(rect, forKey: .rect)
        try c.encode(style, forKey: .style)
        try c.encode(strength, forKey: .strength)
    }
}

extension Annotation.TextBox: Codable {
    private enum CodingKeys: String, CodingKey {
        case origin, string, fontSize, hasBackground, backgroundColor, isBold, replacing
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(origin: try c.decode(CGPoint.self, forKey: .origin),
                  string: try c.decode(String.self, forKey: .string),
                  fontSize: try c.decode(CGFloat.self, forKey: .fontSize),
                  hasBackground: try c.decode(Bool.self, forKey: .hasBackground),
                  backgroundColor: NSColor(hexString: try c.decode(String.self, forKey: .backgroundColor)) ?? .white,
                  isBold: try c.decodeIfPresent(Bool.self, forKey: .isBold) ?? true,
                  replacing: try c.decodeIfPresent(CGRect.self, forKey: .replacing))
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(origin, forKey: .origin)
        try c.encode(string, forKey: .string)
        try c.encode(fontSize, forKey: .fontSize)
        try c.encode(hasBackground, forKey: .hasBackground)
        try c.encode(backgroundColor.hexString, forKey: .backgroundColor)
        try c.encode(isBold, forKey: .isBold)
        try c.encodeIfPresent(replacing, forKey: .replacing)
    }
}

extension Annotation: Codable {
    private enum CodingKeys: String, CodingKey {
        case id, type, color, lineWidth, rect, from, to, text, obfuscation, points
    }

    private enum KindType: String, Codable {
        case rectangle, ellipse, arrow, text, obfuscate, highlight
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let kind: Kind
        switch try c.decode(KindType.self, forKey: .type) {
        case .rectangle: kind = .rectangle(try c.decode(CGRect.self, forKey: .rect))
        case .ellipse: kind = .ellipse(try c.decode(CGRect.self, forKey: .rect))
        case .arrow: kind = .arrow(from: try c.decode(CGPoint.self, forKey: .from), to: try c.decode(CGPoint.self, forKey: .to))
        case .text: kind = .text(try c.decode(TextBox.self, forKey: .text))
        case .obfuscate: kind = .obfuscate(try c.decode(Obfuscation.self, forKey: .obfuscation))
        case .highlight: kind = .highlight(try c.decode([CGPoint].self, forKey: .points))
        }
        self.init(id: try c.decode(UUID.self, forKey: .id),
                  kind: kind,
                  color: NSColor(hexString: try c.decode(String.self, forKey: .color)) ?? .systemRed,
                  lineWidth: try c.decode(CGFloat.self, forKey: .lineWidth))
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(id, forKey: .id)
        try c.encode(color.hexString, forKey: .color)
        try c.encode(lineWidth, forKey: .lineWidth)
        switch kind {
        case .rectangle(let r):
            try c.encode(KindType.rectangle, forKey: .type)
            try c.encode(r, forKey: .rect)
        case .ellipse(let r):
            try c.encode(KindType.ellipse, forKey: .type)
            try c.encode(r, forKey: .rect)
        case .arrow(let a, let b):
            try c.encode(KindType.arrow, forKey: .type)
            try c.encode(a, forKey: .from)
            try c.encode(b, forKey: .to)
        case .text(let box):
            try c.encode(KindType.text, forKey: .type)
            try c.encode(box, forKey: .text)
        case .obfuscate(let o):
            try c.encode(KindType.obfuscate, forKey: .type)
            try c.encode(o, forKey: .obfuscation)
        case .highlight(let points):
            try c.encode(KindType.highlight, forKey: .type)
            try c.encode(points, forKey: .points)
        }
    }
}
