import AppKit

struct Seam {
    let vertical:Bool
    let positive:Bool
    let low,high:CGFloat
    init?(_ a:CGRect,_ b:CGRect) {
        if abs(a.maxX-b.minX)<1 || abs(a.minX-b.maxX)<1 {
            vertical=true; positive=abs(a.maxX-b.minX)<1
            low=max(a.minY,b.minY); high=min(a.maxY,b.maxY)
        } else if abs(a.maxY-b.minY)<1 || abs(a.minY-b.maxY)<1 {
            vertical=false; positive=abs(a.maxY-b.minY)<1
            low=max(a.minX,b.minX); high=min(a.maxX,b.maxX)
        } else { return nil }
        if high<=low { return nil }
    }
    func touches(_ rect:CGRect,_ area:CGRect)->Bool {
        if vertical {
            return rect.midY>=low && rect.midY<=high && (positive ? area.maxX-rect.maxX:rect.minX-area.minX)<6
        }
        return rect.midX>=low && rect.midX<=high && (positive ? area.maxY-rect.maxY:rect.minY-area.minY)<6
    }
    func arrival(_ p:CGPoint,_ area:CGRect,_ r:CGFloat)->CGPoint {
        if vertical { return CGPoint(x:positive ? area.minX+r:area.maxX-r,y:min(area.maxY-r,max(area.minY+r,p.y))) }
        return CGPoint(x:min(area.maxX-r,max(area.minX+r,p.x)),y:positive ? area.minY+r:area.maxY-r)
    }
}

