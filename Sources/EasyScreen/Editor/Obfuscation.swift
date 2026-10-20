import AppKit
import CoreImage

enum ObfuscationStyle: String, CaseIterable, Identifiable {
    case pixelate, blur, redact

    var id: String { rawValue }

    var title: String {
        switch self {
        case .pixelate: return "Pixelate"
        case .blur: return "Blur"
        case .redact: return "Solid"
        }
    }
}

/// A region of the screenshot to hide. The effect is computed from the
/// original pixels, so nothing underneath survives in the exported image.
struct Obfuscation: Equatable {
    var rect: CGRect
    var style: ObfuscationStyle
    /// Pixelate: block size. Blur: blur radius. Both in image points; larger
    /// values hide more and are harder to reverse.
    var strength: CGFloat

    static let strengthRange: ClosedRange<CGFloat> = 4...40
    static let defaultStrength: CGFloat = 12
}

/// Per-screenshot rendering state shared by the canvas and the exporter: the
/// source pixels plus a small cache of obfuscated regions (computing a blur on
/// every redraw while dragging would be wasteful).
final class AnnotationRenderContext {
    let image: CGImage
    let scale: CGFloat

    private struct Key: Hashable {
        var x: Int, y: Int, width: Int, height: Int
        var style: ObfuscationStyle
        var strength: Int
    }

    private var cache: [Key: CGImage] = [:]
    private static let ciContext = CIContext(options: [.cacheIntermediates: false])

    init(image: CGImage, scale: CGFloat) {
        self.image = image
        self.scale = scale
    }

    /// The pixel rectangle (integral, inside the image) that `rect` covers.
    func pixelRect(for rect: CGRect) -> CGRect {
        CGRect(x: rect.minX * scale, y: rect.minY * scale, width: rect.width * scale, height: rect.height * scale)
            .integral
            .intersection(CGRect(x: 0, y: 0, width: image.width, height: image.height))
    }

    /// Obfuscated pixels for `pixelRect`. Pixelate and blur only ever read
    /// pixels inside the region.
    func obfuscatedImage(pixelRect: CGRect, style: ObfuscationStyle, strength: CGFloat) -> CGImage? {
        let key = Key(x: Int(pixelRect.minX), y: Int(pixelRect.minY), width: Int(pixelRect.width),
                      height: Int(pixelRect.height), style: style, strength: Int((strength * 10).rounded()))
        if let cached = cache[key] { return cached }
        guard let crop = image.cropping(to: pixelRect) else { return nil }

        let result: CGImage?
        switch style {
        case .pixelate:
            result = Self.pixelate(crop, block: max(2, Int((strength * scale).rounded())))
        case .blur:
            result = Self.blur(crop, sigma: max(2, strength * scale * 0.5))
        case .redact:
            result = nil
        }
        if let result {
            if cache.count > 24 { cache.removeAll() }
            cache[key] = result
        }
        return result
    }

    private static func workingSpace(for image: CGImage) -> CGColorSpace {
        if let space = image.colorSpace, space.model == .rgb { return space }
        return CGColorSpace(name: CGColorSpace.sRGB)!
    }

    /// Replaces every `block`×`block` tile with its average color.
    static func pixelate(_ crop: CGImage, block: Int) -> CGImage? {
        let w = crop.width, h = crop.height
        let space = workingSpace(for: crop)
        let info = CGImageAlphaInfo.premultipliedLast.rawValue
        var bytes = [UInt8](repeating: 0, count: w * h * 4)

        let drawn: Bool = bytes.withUnsafeMutableBytes { raw in
            guard let ctx = CGContext(data: raw.baseAddress, width: w, height: h, bitsPerComponent: 8,
                                      bytesPerRow: w * 4, space: space, bitmapInfo: info)
            else { return false }
            ctx.draw(crop, in: CGRect(x: 0, y: 0, width: w, height: h))
            return true
        }
        guard drawn else { return nil }

        let block = max(1, block)
        for tileY in stride(from: 0, to: h, by: block) {
            for tileX in stride(from: 0, to: w, by: block) {
                let endY = min(tileY + block, h), endX = min(tileX + block, w)
                var sums = (r: 0, g: 0, b: 0, a: 0)
                for y in tileY..<endY {
                    var offset = (y * w + tileX) * 4
                    for _ in tileX..<endX {
                        sums.r += Int(bytes[offset]); sums.g += Int(bytes[offset + 1])
                        sums.b += Int(bytes[offset + 2]); sums.a += Int(bytes[offset + 3])
                        offset += 4
                    }
                }
                let count = (endY - tileY) * (endX - tileX)
                let average = [UInt8(sums.r / count), UInt8(sums.g / count), UInt8(sums.b / count), UInt8(sums.a / count)]
                for y in tileY..<endY {
                    var offset = (y * w + tileX) * 4
                    for _ in tileX..<endX {
                        bytes[offset] = average[0]; bytes[offset + 1] = average[1]
                        bytes[offset + 2] = average[2]; bytes[offset + 3] = average[3]
                        offset += 4
                    }
                }
            }
        }

        return bytes.withUnsafeMutableBytes { raw in
            guard let ctx = CGContext(data: raw.baseAddress, width: w, height: h, bitsPerComponent: 8,
                                      bytesPerRow: w * 4, space: space, bitmapInfo: info)
            else { return nil }
            return ctx.makeImage()
        }
    }

    /// Gaussian blur that stays inside the region (edges are extended, not faded).
    static func blur(_ crop: CGImage, sigma: CGFloat) -> CGImage? {
        let input = CIImage(cgImage: crop)
        let output = input.clampedToExtent()
            .applyingGaussianBlur(sigma: Double(sigma))
            .cropped(to: input.extent)
        return ciContext.createCGImage(output, from: input.extent, format: .RGBA8, colorSpace: workingSpace(for: crop))
    }
}

extension AnnotationRenderer {
    static let redactionColor = NSColor(white: 0.06, alpha: 1)

    /// Draws the obfuscated pixels (or a solid block) over the region, aligned
    /// to the pixel grid so no original pixel peeks out at the edges.
    static func drawObfuscation(_ obfuscation: Obfuscation, context: AnnotationRenderContext) {
        let pixelRect = context.pixelRect(for: obfuscation.rect.standardized)
        guard !pixelRect.isEmpty else { return }
        let scale = context.scale
        let destination = CGRect(x: pixelRect.minX / scale, y: pixelRect.minY / scale,
                                 width: pixelRect.width / scale, height: pixelRect.height / scale)

        if obfuscation.style == .redact {
            redactionColor.setFill()
            destination.fill()
            return
        }
        guard let image = context.obfuscatedImage(pixelRect: pixelRect, style: obfuscation.style,
                                                  strength: obfuscation.strength)
        else { return }
        NSImage(cgImage: image, size: destination.size)
            .draw(in: destination, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
    }
}
