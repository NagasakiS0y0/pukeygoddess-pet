import Foundation
import CoreGraphics

struct Wall {
    let a,b: CGPoint
    let id: Int
    var length: CGFloat { hypot(b.x-a.x,b.y-a.y) }
    func point(_ d: CGFloat) -> CGPoint {
        CGPoint(x:a.x+(b.x-a.x)*d/length,y:a.y+(b.y-a.y)*d/length)
    }
    var floor: Bool { b.x>a.x }
}
struct Outline {
    let walls:[Wall]
    let length:CGFloat
    init(_ walls:[Wall]) {
        self.walls=walls
        length=walls.reduce(0){$0+$1.length}
    }
    func sample(_ d:CGFloat) -> (CGPoint,Wall) {
        var t=d.truncatingRemainder(dividingBy:length)
        if t<0 { t+=length }
        for w in walls {
            if t<w.length { return (w.point(t),w) }
            t-=w.length
        }
        return (walls[0].a,walls[0])
    }
    func nearest(_ p:CGPoint, floorOnly:Bool=false, prefer:Int?=nil) -> (CGFloat,CGFloat) {
        var offset:CGFloat=0, best:CGFloat = .infinity, pos:CGFloat=0
        for w in walls {
            defer { offset+=w.length }
            if floorOnly && !w.floor { continue }
            let dx=w.b.x-w.a.x, dy=w.b.y-w.a.y
            let d=max(0,min(w.length,((p.x-w.a.x)*dx+(p.y-w.a.y)*dy)/w.length))
            let q=w.point(d)
            let error=hypot(q.x-p.x,q.y-p.y)+(prefer == nil || prefer == w.id ? 0:20)
            if error<best { best=error; pos=offset+min(w.length-0.00001,d) }
        }
        return (pos,best)
    }
    func pose(_ d:CGFloat,_ width:CGFloat,_ height:CGFloat,_ smooth:Bool) -> Pose {
        let (p,w)=sample(d)
        let r=min(length/10,min(width*0.34,height*0.5))
        let l=sample(d-r).0, h=sample(d+r).0
        var c=p
        if smooth {
            c.x=(l.x+2*p.x+h.x)/4
            c.y=(l.y+2*p.y+h.y)/4
        }
        let a=smooth && l != h ? atan2(h.y-l.y,h.x-l.x):atan2(w.b.y-w.a.y,w.b.x-w.a.x)
        let x=abs(cos(a)), y=abs(sin(a))
        return Pose(center:c,angle:a,size:CGSize(width:x*width+y*height,height:y*width+x*height))
    }
    // Expand obstacles by half the visible height. Interior seams and narrow gaps disappear.
    static func build(_ screen:CGRect,_ windows:[(Int,CGRect)],_ height:CGFloat) -> [Outline] {
        let r=height/2
        let box=screen.insetBy(dx:r,dy:r)
        if box.isEmpty { return [] }
        var xs:Set<CGFloat>=[box.minX,box.maxX], ys:Set<CGFloat>=[box.minY,box.maxY]
        var obstacles:[(Int,CGRect)]=[]
        for (id,rect) in windows {
            let q=box.intersection(rect.insetBy(dx:-r,dy:-r))
            if q.isEmpty { continue }
            xs.insert(q.minX); xs.insert(q.maxX); ys.insert(q.minY); ys.insert(q.maxY)
            obstacles.append((id,q))
        }
        let x=xs.sorted(), y=ys.sorted(), nx=x.count, ny=y.count
        var grid=Array(repeating:0,count:nx*ny)
        for (id,q) in obstacles.reversed() {
            for j in y.firstIndex(of:q.minY)!..<y.firstIndex(of:q.maxY)! {
                for i in x.firstIndex(of:q.minX)!..<x.firstIndex(of:q.maxX)! { grid[j*nx+i]=id }
            }
        }
        var next=[Int:[(Int,Int)]]()
        func add(_ from:Int,_ to:Int,_ neighbor:Int) {
            if neighbor != 0 { next[from,default:[]].append((to,max(0,neighbor))) }
        }
        for j in 0..<ny-1 {
            for i in 0..<nx-1 {
                let k=j*nx+i
                if grid[k] != 0 { continue }
                add(k,k+1,j==0 ? -1:grid[k-nx])
                add(k+1,k+1+nx,i==nx-2 ? -1:grid[k+1])
                add(k+1+nx,k+nx,j==ny-2 ? -1:grid[k+nx])
                add(k+nx,k,i==0 ? -1:grid[k-1])
            }
        }
        func pt(_ k:Int)->CGPoint { CGPoint(x:x[k%nx],y:y[k/nx]) }
        var loops=[Outline]()
        while let start=next.keys.first {
            var k=start, walls=[Wall]()
            repeat {
                guard var choices=next.removeValue(forKey:k) else { break }
                var index=0
                if choices.count>1, let prev=walls.last {
                    index=choices.firstIndex { dest,_ in
                        let q=pt(dest)
                        return (prev.b.x-prev.a.x)*(q.y-prev.b.y)>(prev.b.y-prev.a.y)*(q.x-prev.b.x)
                    } ?? 0
                }
                let (dest,id)=choices.remove(at:index)
                if !choices.isEmpty { next[k]=choices }
                walls.append(Wall(a:pt(k),b:pt(dest),id:id))
                k=dest
            } while k != start
            if k==start && walls.count>=4 {
                let loop=Outline(walls)
                if loop.length>height*2 { loops.append(loop) }
            }
        }
        return loops
    }
}

struct Shake {
    var last=0.0, reversals=0, sign=0, owner=0
    mutating func update(_ id:Int,_ dx:CGFloat,_ dy:CGFloat,_ time:Double)->Bool {
        if owner != id || time-last>0.32 { self=Shake(); owner=id }
        let delta=abs(dx)>abs(dy) ? dx:dy
        guard abs(delta)>15 else { return false }
        let s=delta>0 ? 1 : -1
        if sign == -s { reversals+=1 }
        sign=s; last=time
        return reversals>=2
    }
}
