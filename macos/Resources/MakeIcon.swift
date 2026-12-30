import AppKit

let folder = URL(fileURLWithPath: CommandLine.arguments[1])
for size in [16,32,128,256,512] {
    for scale in 1...2 {
        let n = size * scale
        let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: n, pixelsHigh: n, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)!
        let context = NSGraphicsContext.current!.cgContext
        context.scaleBy(x: CGFloat(n)/1024, y: CGFloat(n)/1024)
        let tile = NSBezierPath(roundedRect: NSRect(x: 100,y: 100,width: 824,height: 824), xRadius: 188,yRadius: 188)
        context.saveGState()
        context.setShadow(offset: CGSize(width: 0,height: -14), blur: 26,color: NSColor.black.withAlphaComponent(0.28).cgColor)
        NSColor.black.setFill()
        tile.fill()
        context.restoreGState()
        NSGradient(starting: NSColor(srgbRed: 0.035,green: 0.09,blue: 0.18,alpha: 1), ending: NSColor(srgbRed: 0.12,green: 0.31,blue: 0.39,alpha: 1))!.draw(in: tile, angle: 90)
        let center = NSPoint(x: 512,y: 474)
        func arc(_ end: CGFloat, _ color: NSColor) {
            let path = NSBezierPath()
            path.appendArc(withCenter: center,radius: 277,startAngle: 211,endAngle: end,clockwise: true)
            path.lineWidth = 92
            path.lineCapStyle = .round
            color.setStroke()
            path.stroke()
        }
        arc(-31, .white.withAlphaComponent(0.25))
        arc(49, NSColor(srgbRed: 0.26,green: 1,blue: 0.71,alpha: 1))
        let needle = NSBezierPath()
        needle.move(to: NSPoint(x: 457,y: 521))
        needle.line(to: NSPoint(x: 645,y: 627))
        needle.line(to: NSPoint(x: 567,y: 427))
        needle.close()
        NSColor.white.setFill()
        needle.fill()
        NSBezierPath(ovalIn: NSRect(x: 440,y: 402,width: 144,height: 144)).fill()
        NSGraphicsContext.restoreGraphicsState()
        let name = "icon_\(size)x\(size)" + (scale == 2 ? "@2x" : "") + ".png"
        try bitmap.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(name))
    }
}
