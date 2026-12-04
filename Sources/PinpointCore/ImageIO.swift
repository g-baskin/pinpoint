import AppKit
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

public enum Clipboard {
    public static func writeCapturePNG(_ image: CGImage, to pasteboard: NSPasteboard = .general) throws {
        guard let png = ImageFiles.encode(image) else { throw LibraryError("Could not encode capture for the clipboard") }
        let item = NSPasteboardItem()
        guard item.setData(png, forType: .png) else { throw LibraryError("Could not prepare capture for the clipboard") }
        pasteboard.clearContents()
        guard pasteboard.writeObjects([item]) else { throw LibraryError("Could not write capture to the clipboard") }
    }

    /// Writes one item with PNG and TIFF, plus the file's URL when given: image apps paste the pixels,
    /// while terminals and Finder, which can't take image data, get the file.
    @discardableResult
    public static func writeImage(_ image: CGImage, fileURL: URL? = nil, to pasteboard: NSPasteboard = .general) -> Bool {
        guard let png = ImageFiles.encode(image) else { return false }
        let item = NSPasteboardItem()
        item.setData(png, forType: .png)
        if let tiff = NSImage(cgImage: image, size: NSSize(width: image.width, height: image.height)).tiffRepresentation {
            item.setData(tiff, forType: .tiff)
        }
        if let fileURL { item.setString(fileURL.absoluteString, forType: .fileURL) }
        pasteboard.clearContents()
        return pasteboard.writeObjects([item])
    }
}

public enum ImageFiles {
    public static func load(_ url: URL) -> CGImage? {
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        return CGImageSourceCreateImageAtIndex(src, 0, [kCGImageSourceShouldCache: true] as CFDictionary)
    }

    public static func encode(_ image: CGImage, type: UTType = .png, quality: Double = 0.9) -> Data? {
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, type.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(dest, image, [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
        guard CGImageDestinationFinalize(dest) else { return nil }
        return data as Data
    }

    public static func write(_ image: CGImage, to url: URL, type: UTType = .png, quality: Double = 0.9) throws {
        guard let data = encode(image, type: type, quality: quality) else {
            throw NSError(domain: "Pinpoint", code: 1, userInfo: [NSLocalizedDescriptionKey: "Could not encode image"])
        }
        try data.write(to: url, options: .atomic)
    }

    /// Downscales so the long edge is at most `maxDimension`. Returns the image and the scale applied (<= 1).
    public static func downscaled(_ image: CGImage, maxDimension: Int) -> (CGImage, CGFloat) {
        let longEdge = max(image.width, image.height)
        guard longEdge > maxDimension else { return (image, 1) }
        let s = CGFloat(maxDimension) / CGFloat(longEdge)
        let w = max(1, Int(CGFloat(image.width) * s)), h = max(1, Int(CGFloat(image.height) * s))
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return (image, 1) }
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        guard let out = ctx.makeImage() else { return (image, 1) }
        return (out, s)
    }

    /// PNG bytes suitable for sending to a vision model, plus the scale from original pixels to sent pixels.
    public static func forModel(_ image: CGImage, maxDimension: Int = 1568) -> (data: Data, scale: CGFloat, size: CGSize) {
        let (img, s) = downscaled(image, maxDimension: maxDimension)
        let data = encode(img, type: .png) ?? Data()
        return (data, s, CGSize(width: img.width, height: img.height))
    }
}
