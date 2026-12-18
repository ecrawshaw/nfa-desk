import AppKit
import CoreText

// NFA Desk's icon: an engraved tax stamp, tilted with a shadow, on a charcoal tile.
// Drawn in 100-unit coordinates, y down, to match the design mockup's SVG.
//   make-icon.swift <dir>               macOS .iconset folder (build-app.sh turns it into AppIcon.icns)
//   make-icon.swift --ico <file>        Windows .ico (PNG entries, 16-256 px)
//   make-icon.swift --png <size> <file> one PNG, for previews

func color(_ hex: UInt32, _ alpha: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat((hex >> 16) & 0xFF) / 255, green: CGFloat((hex >> 8) & 0xFF) / 255,
            blue: CGFloat(hex & 0xFF) / 255, alpha: alpha)
}

/// `inset` is the empty margin around the tile, as a fraction of the size: macOS icons sit on a grid with a margin.
func render(size: Int, inset: CGFloat) -> Data {
    let s = CGFloat(size)
    let space = CGColorSpace(name: CGColorSpace.sRGB)!
    let context = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    let unit = s * (1 - 2 * inset) / 100   // pixels per design unit
    context.translateBy(x: 0, y: s)
    context.scaleBy(x: 1, y: -1)
    context.translateBy(x: s * inset, y: s * inset)
    context.scaleBy(x: unit, y: unit)

    // Tile.
    let tile = CGPath(roundedRect: CGRect(x: 0, y: 0, width: 100, height: 100), cornerWidth: 23, cornerHeight: 23, transform: nil)
    context.saveGState()
    context.addPath(tile)
    context.clip()
    let tileGradient = CGGradient(colorsSpace: space, colors: [color(0x2E3236), color(0x121416)] as CFArray, locations: [0, 1])!
    context.drawLinearGradient(tileGradient, start: CGPoint(x: 0, y: 0), end: CGPoint(x: 0, y: 100), options: [])

    // Stamp, turned 7° counterclockwise about the centre.
    context.translateBy(x: 50, y: 50)
    context.rotate(by: -7 * .pi / 180)
    context.translateBy(x: -50, y: -50)

    // Paper and engraved panel with a perforated edge, shadowed as one piece.
    // Shadow offsets are in device pixels with y up, so "down" is negative.
    context.saveGState()
    context.setShadow(offset: CGSize(width: 0, height: -1.6 * unit), blur: 3.6 * unit, color: color(0x000000, 0.55))
    context.beginTransparencyLayer(auxiliaryInfo: nil)
    let paper = CGRect(x: 24, y: 18, width: 52, height: 64)
    context.setFillColor(color(0xF3EEDF))
    context.fill(paper)
    context.setFillColor(color(0x2D5E48))
    context.fill(CGRect(x: 28.5, y: 22.5, width: 43, height: 55))
    context.setBlendMode(.clear)
    let perimeter = 2 * (paper.width + paper.height), holes = 52
    for index in 0..<holes {
        let distance = perimeter * CGFloat(index) / CGFloat(holes)
        let point: CGPoint
        switch distance {
        case ..<paper.width: point = CGPoint(x: paper.minX + distance, y: paper.minY)
        case ..<(paper.width + paper.height): point = CGPoint(x: paper.maxX, y: paper.minY + distance - paper.width)
        case ..<(2 * paper.width + paper.height): point = CGPoint(x: paper.maxX - (distance - paper.width - paper.height), y: paper.maxY)
        default: point = CGPoint(x: paper.minX, y: paper.maxY - (distance - 2 * paper.width - paper.height))
        }
        context.fillEllipse(in: CGRect(x: point.x - 1.4, y: point.y - 1.4, width: 2.8, height: 2.8))
    }
    context.setBlendMode(.normal)
    context.endTransparencyLayer()
    context.restoreGState()

    // Engraved rings, centre dot and rule.
    context.setStrokeColor(color(0xCFE0D5, 0.6))
    context.setLineWidth(0.5)
    for radius: CGFloat in [4, 7, 10, 13] {
        context.strokeEllipse(in: CGRect(x: 50 - radius, y: 44 - radius, width: 2 * radius, height: 2 * radius))
    }
    context.strokeLineSegments(between: [CGPoint(x: 34, y: 71.5), CGPoint(x: 66, y: 71.5)])
    context.setFillColor(color(0xF3EEDF))
    context.fillEllipse(in: CGRect(x: 48, y: 42, width: 4, height: 4))

    // "NFA", centred on x = 50 with its baseline at y = 67.5.
    let font = CTFontCreateWithName("Georgia-Bold" as CFString, 9, nil)
    let text = NSAttributedString(string: "NFA", attributes: [
        NSAttributedString.Key(kCTFontAttributeName as String): font,
        NSAttributedString.Key(kCTForegroundColorAttributeName as String): color(0xF3EEDF),
        NSAttributedString.Key(kCTKernAttributeName as String): 1.6,
    ])
    let line = CTLineCreateWithAttributedString(text)
    let width = CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil)) - 1.6  // no tracking after the last letter
    context.saveGState()
    context.translateBy(x: 50 - width / 2, y: 67.5)
    context.scaleBy(x: 1, y: -1)
    context.textPosition = .zero
    CTLineDraw(line, context)
    context.restoreGState()
    context.restoreGState()

    let bitmap = NSBitmapImageRep(cgImage: context.makeImage()!)
    return bitmap.representation(using: .png, properties: [:])!
}

func ico(_ sizes: [Int]) -> Data {
    let images = sizes.map { render(size: $0, inset: 0.02) }
    var data = Data()
    func append<T: FixedWidthInteger>(_ value: T) { withUnsafeBytes(of: value.littleEndian) { data.append(contentsOf: $0) } }
    append(UInt16(0)); append(UInt16(1)); append(UInt16(sizes.count))
    var offset = 6 + 16 * sizes.count
    for (size, png) in zip(sizes, images) {
        data.append(UInt8(size >= 256 ? 0 : size)); data.append(UInt8(size >= 256 ? 0 : size))
        data.append(0); data.append(0)
        append(UInt16(1)); append(UInt16(32)); append(UInt32(png.count)); append(UInt32(offset))
        offset += png.count
    }
    images.forEach { data.append($0) }
    return data
}

let arguments = CommandLine.arguments
switch arguments.dropFirst().first {
case "--ico":
    try ico([16, 20, 24, 32, 40, 48, 64, 128, 256]).write(to: URL(fileURLWithPath: arguments[2]))
case "--png":
    try render(size: Int(arguments[2])!, inset: 0.08).write(to: URL(fileURLWithPath: arguments[3]))
default:
    let output = URL(fileURLWithPath: arguments[1], isDirectory: true)
    try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
    for size in [16, 32, 64, 128, 256, 512, 1024] {
        let png = render(size: size, inset: 0.08)
        // iconutil expects both normal and @2x filenames.
        if size <= 512 { try png.write(to: output.appendingPathComponent("icon_\(size)x\(size).png")) }
        if size >= 32 { try png.write(to: output.appendingPathComponent("icon_\(size / 2)x\(size / 2)@2x.png")) }
    }
}
