import Foundation
import CoreGraphics
@main struct Checks {
    static func checkTempo(rate:Double) {
        let analyzer=PCMAnalyzer()
        func play(_ tempo:Double, _ seconds:Int, fill:Bool=false) {
            let period=60/tempo
            var block=[Double]()
            for i in 0..<Int(rate)*seconds {
                let t=Double(i)/rate
                let u=t.truncatingRemainder(dividingBy:period)
                let kick=0.4*sin(2*Double.pi*95*u)*exp(-32*u)
                let extra=fill ? 0.28*sin(2*Double.pi*410*t)*exp(-40*t.truncatingRemainder(dividingBy:0.18)):0
                block.append(kick+extra+0.008*sin(2*Double.pi*660*t))
                if block.count==1024 { analyzer.feed(block,rate:rate); block.removeAll(keepingCapacity:true) }
            }
            analyzer.feed(block,rate:rate)
            print(rate,tempo,analyzer.pulse.bpm,analyzer.pulse.phase)
        }
        play(123.5,12)
        precondition(abs(analyzer.pulse.bpm-123.5)<1)
        let phase=analyzer.pulse.phase-12*123.5/60
        precondition(abs(phase-phase.rounded())<0.10)
        play(123.5,1,fill:true)
        precondition(abs(analyzer.pulse.bpm-123.5)<1)
        play(96,13)
        precondition(abs(analyzer.pulse.bpm-96)<1)
        analyzer.feed(Array(repeating:0,count:Int(rate)),rate:rate)
        precondition(analyzer.pulse.bpm==0)
        play(144,8)
        precondition(abs(analyzer.pulse.bpm-144)<1)
    }
    static func main() {
        checkTempo(rate:48000)
        checkTempo(rate:44100)
        for area in [CGRect(x:3,y:90,width:1434,height:770),CGRect(x:90,y:3,width:1347,height:857),CGRect(x:-1440,y:-100,width:1350,height:857)] {
            for h in [28.0,100,260] {
                for crop in [0.0,0.6] {
                    let t = Track(area,inside:true,width:h*496/374,height:h*(1-crop))
                    let floor = t.pose(t.core.width/2)
                    precondition(floor.angle == 0 && abs(floor.rect.minY-area.minY)<0.001)
                    var prev = t.pose(0).rect.keptInside(area)
                    for i in -5000...5000 {
                        let pose = t.pose(t.length*Double(i)/5000)
                        let r = pose.rect.keptInside(area)
                        precondition(area.insetBy(dx:-0.001,dy:-0.001).contains(r))
                        precondition(hypot(r.midX-prev.midX,r.midY-prev.midY)<5)
                        precondition(t.nearest(pose.center).1 < 0.01)
                        prev = r
                    }
                }
            }
        }
        for angle: CGFloat in [0.0,CGFloat.pi/2,CGFloat.pi,CGFloat.pi*1.5,CGFloat.pi/4] {
            let p=Pose(center:CGPoint(x:150,y:200),angle:angle,size:.zero)
            for phase in [Double.pi/2,-Double.pi/2,0] {
                let scale=crawlScale(phase,0.5)
                precondition(scale.height==1 && (0.96...1.04).contains(scale.width))
                let q=p.scaledForCrawl(width:133,height:100,scale:scale)
                precondition(abs(q.center.x+sin(angle)*50*scale.height-150-sin(angle)*50)<0.001)
                precondition(abs(q.center.y-cos(angle)*50*scale.height-200+cos(angle)*50)<0.001)
            }
        }
        let main=CGRect(x:0,y:0,width:2339,height:979)
        let left=CGRect(x:-1440,y:47,width:1440,height:932)
        let seam=Seam(main,left)!
        precondition(seam.touches(CGRect(x:3,y:90,width:100,height:133),main))
        precondition(!seam.touches(CGRect(x:3,y:0,width:20,height:20),main))
        precondition(seam.arrival(CGPoint(x:52,y:690),left,50)==CGPoint(x:-50,y:690))
        precondition(Seam(left,main)!.arrival(CGPoint(x:-80,y:60),main,50).x==50)
        precondition(Seam(main,main.offsetBy(dx:0,dy:979))!.arrival(.zero,main,50).y==50)
        precondition(Seam(main,main.offsetBy(dx:2339,dy:979))==nil)
        let area=CGRect(x:0,y:0,width:1600,height:900)
        let a=CGRect(x:210,y:210,width:320,height:280)
        let b=a.offsetBy(dx:650,dy:0)
        let paths=Outline.build(area,[(1,a),(2,b)],80)
        precondition(paths.count==3)
        for dx in [240.0,360.0] {
            let loops=Outline.build(area,[(1,a),(2,a.offsetBy(dx:dx,dy:100))],80)
            precondition(loops.count==2)
            let common=loops.first{$0.walls.contains{$0.id==1}}!
            precondition(common.walls.contains{$0.id==2})
            for w in common.walls {
                let p=w.point(w.length/2)
                precondition(!a.contains(p) && !a.offsetBy(dx:dx,dy:100).contains(p))
            }
        }
        precondition(Outline.build(area,[(1,area)],80).isEmpty)
        var shake=Shake()
        precondition(!shake.update(1,45,0,1))
        precondition(!shake.update(1,-45,0,1.1))
        precondition(shake.update(1,40,0,1.2))
        for period in [40,50,67] {
            var beat=Pulse()
            for i in 0..<800 { beat.push(i%period==0 ? 0.7:0.02) }
            precondition(beat.active && abs(beat.bpm-6000/Double(period))<1)
            for _ in 0..<160 { beat.push(0) }
            precondition(!beat.active)
        }
        var gate=PlaybackGate()
        gate.update(true,at:0)
        gate.update(false,at:0.3)
        precondition(!gate.playing)
        gate.update(true,at:1)
        gate.update(true,at:1.8)
        precondition(gate.playing)
        gate.update(false,at:2)
        precondition(gate.playing)
        gate.update(false,at:3)
        precondition(!gate.playing)
        var sparse=Pulse()
        for i in 0..<800 { sparse.push(i%50==0 ? 0.08:0) }
        precondition(sparse.active && abs(sparse.bpm-120)<1)
        print("Seams, sparse pulse, 18 layouts, disjoint/overlap/gap/maximized, shake, 90/120/150 BPM and silence OK")
    }
}
