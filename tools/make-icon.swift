import AppKit

let output = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
for size in [16, 32, 64, 128, 256, 512, 1024] {
    let image = NSImage(size: NSSize(width: size, height: size))
    image.lockFocus()
    let s = CGFloat(size)
    let rect = NSRect(x: s * 0.08, y: s * 0.08, width: s * 0.84, height: s * 0.84)
    let background = NSBezierPath(roundedRect: rect, xRadius: s * 0.19, yRadius: s * 0.19)
    NSGradient(starting: NSColor(red: 0.45, green: 0.39, blue: 0.91, alpha: 1),
               ending: NSColor(red: 0.24, green: 0.22, blue: 0.59, alpha: 1))!.draw(in: background, angle: -80)
    let paper = NSBezierPath(roundedRect: NSRect(x: s * 0.30, y: s * 0.24, width: s * 0.40, height: s * 0.53),
                             xRadius: s * 0.035, yRadius: s * 0.035)
    NSColor.white.withAlphaComponent(0.95).setFill()
    paper.fill()
    NSColor(red: 0.39, green: 0.34, blue: 0.80, alpha: 1).setStroke()
    for y in [0.62, 0.53, 0.44, 0.35] {
        let line = NSBezierPath()
        line.lineWidth = s * 0.022
        line.lineCapStyle = .round
        line.move(to: NSPoint(x: s * 0.38, y: s * y))
        line.line(to: NSPoint(x: s * (y == 0.35 ? 0.52 : 0.62), y: s * y))
        line.stroke()
    }
    image.unlockFocus()
    let bitmap = NSBitmapImageRep(data: image.tiffRepresentation!)!
    let png = bitmap.representation(using: .png, properties: [:])!
    // iconutil expects both normal and @2x filenames.
    if size <= 512 { try png.write(to: output.appendingPathComponent("icon_\(size)x\(size).png")) }
    if size >= 32 { try png.write(to: output.appendingPathComponent("icon_\(size / 2)x\(size / 2)@2x.png")) }
}
