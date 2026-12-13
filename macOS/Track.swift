import Foundation
import CoreGraphics

struct Pose {
    var center: CGPoint
    var angle: CGFloat
    var size: CGSize
    var rect: CGRect {
        CGRect(x: center.x-size.width/2, y: center.y-size.height/2, width: size.width, height: size.height)
    }
}

struct Track {
    let bounds: CGRect
    let inside: Bool
    let width, height: CGFloat
    let core: CGRect
    let radius: CGFloat
    init(_ bounds: CGRect, inside: Bool, width: CGFloat, height: CGFloat) {
        self.bounds = bounds
        self.inside = inside
        self.width = width
        self.height = height
        let inset = inside ? min(width*0.85, min(bounds.width,bounds.height)*0.48) : 0
        core = bounds.insetBy(dx: inset, dy: inset)
        radius = inside ? max(0,inset-height/2) : height/2
    }
    var arc: CGFloat { radius * .pi/2 }
    var length: CGFloat { 2*(core.width+core.height)+4*arc }
    // Counterclockwise in AppKit coordinates, beginning at the lower left.
    func pose(_ distance: CGFloat) -> Pose {
        var d = distance.truncatingRemainder(dividingBy: length)
        if d < 0 { d += length }
        var point = CGPoint(x:core.minX,y:core.minY)
        var a: CGFloat = 0
        for side in 0..<4 {
            let n = side%2 == 0 ? core.width : core.height
            point.x += cos(a)*min(n,d)
            point.y += sin(a)*min(n,d)
            d -= n
            if d <= 0 { break }
            a += min(d,arc)/radius
            d -= arc
            if d <= 0 { break }
        }
        point.x += sin(a)*radius
        point.y -= cos(a)*radius
        let c = abs(cos(a)), s = abs(sin(a))
        let size = CGSize(width: width*c+height*s,height: width*s+height*c)
        return Pose(center: point, angle: inside ? a : a + .pi, size:size)
    }
    func nearest(_ p: CGPoint) -> (CGFloat, CGFloat) {
        var best: (CGFloat,CGFloat) = (0,.infinity)
        var start: CGFloat = 0
        let offsets = [p.x-core.minX,p.y-core.minY,core.maxX-p.x,core.maxY-p.y]
        for i in 0..<4 {
            let n = i%2 == 0 ? core.width : core.height
            let end = start+n
            let corner = pose(end)
            let x = corner.center.x - sin(CGFloat(i)*(.pi/2))*radius
            let y = corner.center.y + cos(CGFloat(i)*(.pi/2))*radius
            var angle = atan2(p.y-y,p.x-x) + .pi/2 - CGFloat(i)*(.pi/2)
            if angle < 0 { angle += 2 * .pi }
            for t in [start+max(0,min(n,offsets[i])),end+min(.pi/2,angle)*radius] {
                let q = pose(t).center
                let dist = hypot(q.x-p.x,q.y-p.y)
                if dist < best.1 { best = (t,dist) }
            }
            start = end+arc
        }
        return best
    }
}

extension CGRect {
    func keptInside(_ area: CGRect) -> CGRect {
        var r = self
        r.origin.x = max(area.minX,min(area.maxX-width,minX))
        r.origin.y = max(area.minY,min(area.maxY-height,minY))
        return r
    }
}

extension Pose {
    // Keep the contact point fixed in the local coordinate system of the edge.
    func scaledForCrawl(width:CGFloat,height:CGFloat,scale:CGSize) -> Pose {
        let x=sin(angle), y=cos(angle)
        let w=width*scale.width
        return Pose(center:center,angle:angle,size:CGSize(
            width:abs(y)*w+abs(x)*height,height:abs(x)*w+abs(y)*height))
    }
}

func crawlScale(_ phase:Double, _ amplitude:Double)->CGSize {
    CGSize(width:1-0.08*amplitude*sin(phase),height:1)
}

enum DockSide: String {
    case bottom, left, right

    static func detect(screen:CGRect,visible:CGRect,hiddenSide:String?) -> DockSide? {
        if visible.minY-screen.minY>2 { return .bottom }
        if visible.minX-screen.minX>2 { return .left }
        if screen.maxX-visible.maxX>2 { return .right }
        return hiddenSide.flatMap(DockSide.init(rawValue:))
    }

    func contains(_ point:CGPoint,area:CGRect,height:CGFloat) -> Bool {
        let distance:CGFloat
        switch self {
        case .bottom: distance=point.y-area.minY
        case .left: distance=point.x-area.minX
        case .right: distance=area.maxX-point.x
        }
        return abs(distance-height/2)<=1.5
    }
}
