import AppKit

extension PetApp {
    var defaults: UserDefaults { .standard }
    func enabled(_ key:String)->Bool { defaults.bool(forKey:key) }
    func configure() {
        defaults.register(defaults:["cross":true,"follow":true,"hop":true,"turn":true,"shake":true,"smooth":true,"thirst":true,"preciseBeat":false,"wriggle":true,"amp":50.0,"frequency":2.0])
        if CommandLine.arguments.contains("--enable-music") {
            defaults.set(true,forKey:"music")
            defaults.set(true,forKey:"preciseBeat")
        }
        if enabled("music") { music.enable(true,beat:enabled("preciseBeat")) }
        scheduleDrink()
        resetDay()
        exploreAt=lastTime+40
        nextTurn=lastTime+RandomTurn.delay()
    }
    func resetDay() {
        let d=Calendar.current.dateComponents([.year,.month,.day],from:Date())
        let today=String(format:"%04d-%02d-%02d",d.year!,d.month!,d.day!)
        if settings.drinkDate != today { settings.drinkDate=today; settings.dailyCount=0; settings.save() }
    }
    func scheduleDrink() {
        let a=max(1,settings.thirstyMinutes)
        nextDrink=lastTime+Double.random(in:a...a*2)*60
    }
    func rebuild(_ area:CGRect, _ items:[(Int,CGRect)]) {
        let current=Dictionary(uniqueKeysWithValues:items)
        guard current != windows || area != previousArea || previousHeight != crawlHeight else { return }
        var built=Outline.build(area,items,crawlHeight)
        if built.isEmpty && items.count>1 { built=Outline.build(area,[items[0]],crawlHeight) }
        let isFallback=built.isEmpty || items.isEmpty
        applyRebuilt(area, current: current, builtPaths: isFallback ? [] : built, isFallback: isFallback)
    }
    func applyRebuilt(_ area:CGRect, current:[Int:CGRect], builtPaths:[Outline], isFallback:Bool) {
        let old=windows
        let resting=["crawl","dance","thirsty","toast","result","dizzy"].contains(mode)
        var point=route?.sample(travel).0 ?? window.frame.midPoint
        let id=route?.sample(travel).1.id ?? 0
        windows=current; previousArea=area; previousHeight=crawlHeight
        paths=builtPaths
        fallback=isFallback
        guard resting else { return }
        if id != 0, let rect=old[id] {
            guard let new=current[id] else { startFall(); return }
            let dx=new.minX-rect.minX, dy=new.minY-rect.minY
            if enabled("shake") && shake.update(id,dx,dy,lastTime) {
                ignoredID=id; ignoreUntil=lastTime+0.45; shake=Shake()
                startFall(); return
            }
            let wall=route!.sample(travel).1
            point.x+=wall.b.y>wall.a.y ? dx : (wall.b.y<wall.a.y ? new.maxX-rect.maxX : dx)
            point.y+=wall.floor ? new.maxY-rect.maxY:dy
        }
        _=locate(point,limit:.infinity,prefer:id)
        if mode=="crawl" { positionOnEdge() }
        else if mode=="dance" { showClipFrame() }
        else {
            let p=currentPose.center
            window.setFrameOrigin(CGRect(x:p.x-window.frame.width/2,y:p.y-crawlHeight/2,width:window.frame.width,height:window.frame.height).keptInside(area).origin)
        }
    }
    var currentPose:Pose { route?.pose(travel,crawlWidth,crawlHeight,enabled("smooth")) ?? track.pose(travel) }
    @discardableResult func locate(_ point:CGPoint,limit:CGFloat, floor:Bool=false,prefer:Int?=nil)->Bool {
        edge=surfaces[0]
        if fallback {
            let p=floor ? CGPoint(x:point.x,y:edge.minY+crawlHeight/2):point
            let (d,e)=track.nearest(p)
            guard e<=limit else { return false }
            travel=floor ? max(0,min(track.core.width,point.x-track.core.minX)):d
            route=nil
            return true
        }
        var best=CGFloat.infinity
        for path in paths {
            let (d,error)=path.nearest(point,floorOnly:floor,prefer:prefer)
            if error<best && error<=limit { best=error; travel=d; route=path }
        }
        return best.isFinite
    }
    func advanceWalk(_ dt:Double) {
        if lastTime>=nextTurn {
            if enabled("turn") && RandomTurn.happens(chance:settings.turnChance) { direction *= -1 }
            nextTurn=lastTime+RandomTurn.delay()
        }
        if lastTime>=nextSpeed {
            targetSpeed=Double.random(in:20...600)
            nextSpeed=lastTime+Double.random(in:3.5...10)
        }
        speed+=(enabled("random") ? targetSpeed-speed:settings.speed-speed)*min(1,dt*3)
        let hz=min(5,max(0.5,defaults.double(forKey:"frequency")))
        let amplitude=enabled("wriggle") ? min(1,max(0.1,defaults.double(forKey:"amp")/100)):0
        crawlPhase=(crawlPhase+dt*hz*2*Double.pi).truncatingRemainder(dividingBy:2*Double.pi)
        travel+=direction*speed*dt*(1+0.10*amplitude*cos(crawlPhase))
        positionOnEdge()
        frameTime+=dt
        if frameTime>0.14 { frameTime=0; frame=(frame+1)%3; petView.image=frames[frame] }
    }
    func dance() {
        let ids=["jump_1","jump_2","shake_1","shake_2","shake_3"]
        nextDance=lastTime+Double.random(in:3...7)
        play(ids.filter{$0 != clipID}.randomElement()!,mode:"dance")
    }
    func musicFrame(_ dt:Double) {
        if !music.active || lastTime-music.stamp>1 || paused {
            mode="crawl"; resetSprite(); positionOnEdge(); return
        }
        if lastTime>=nextDance { dance(); return }
        guard let clip=clips[clipID], enabled("preciseBeat"), music.bpm>0 else { advanceClip(dt); return }
        let total=Double(clip.durationsMs.reduce(0,+))
        let accent=Double(clip.durationsMs.prefix(clip.accentFrameIndex ?? 0).reduce(0,+))
        let step=dt*music.bpm/60
        let targetBeat=music.phase+(lastTime-music.stamp)*music.bpm/60
        let err=(targetBeat-danceBeat).truncatingRemainder(dividingBy:1)
        let wrappedErr=err>0.5 ? err-1 : (err < -0.5 ? err+1 : err)
        danceBeat+=max(0,step+wrappedErr*min(0.25,dt*3))
        var pos=(danceBeat/Double(clip.beatsPerCycle ?? 1)*total+accent).truncatingRemainder(dividingBy:total)
        if pos<0 { pos+=total }
        for (i,n) in clip.durationsMs.enumerated() {
            pos-=Double(n)
            if pos<0 { if frame != i { frame=i; showClipFrame() }; break }
        }
    }
    func falling(_ dt:Double) {
        let area=surfaces[0]
        let old=window.frame
        let x=min(area.maxX-old.width/2,max(area.minX+old.width/2,old.midX+throwSpeed*dt))
        throwSpeed*=exp(-dt*2)
        fallVelocity-=1550*dt
        let y=old.minY+fallVelocity*dt
        var ground=area.minY
        for (id,r) in windows where x>=r.minX && x<=r.maxX && r.maxY<=old.minY+1 {
            if id != ignoredID || lastTime>=ignoreUntil { ground=max(ground,r.maxY) }
        }
        window.setFrameOrigin(CGPoint(x:x-old.width/2,y:max(ground,y)))
        if y<=ground {
            mode="dizzy"; busyUntil=lastTime+1.65
            locate(window.frame.midPoint,limit:.infinity,floor:true)
            setWindowFrame(CGRect(x:x-old.width/2,y:ground,width:old.width,height:old.height*1.38).keptInside(area))
        }
    }
}

extension PetApp {
    // Use the underlying support, not the changing size of the dance frames.
    var musicOnDock:Bool {
        guard enabled("music"), let area=surfaces.first, !edge.isEmpty,
              mode != "drag", mode != "fall", mode != "hop", mode != "cross" else { return false }
        let support=route?.sample(travel)
        guard support?.1.id ?? 0 == 0 else { return false }
        let point=support?.0 ?? track.pose(travel).center
        return dockSide?.contains(point,area:area,height:crawlHeight) == true
    }

    func observeApps() {
        let nc=NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didActivateApplicationNotification,NSWorkspace.activeSpaceDidChangeNotification] {
            nc.addObserver(self,selector:#selector(appChanged),name:name,object:nil)
        }
    }
    @objc func appChanged() {
        if musicOnDock { followAt=0; return }
        if enabled("follow") && NSWorkspace.shared.frontmostApplication?.processIdentifier != ProcessInfo.processInfo.processIdentifier {
            followAt=ProcessInfo.processInfo.systemUptime+0.36
        }
    }
    @objc func goToApp() {
        followAt=lastTime; scan(manual:true); followAt=0
        guard mode != "closing" else { return }
        paused=false
        settings.hidden=false; settings.save()
        transfer(to:frontID)
    }
    func transfer(to id:Int?) {
        let old=currentPose.center
        let attached=route?.sample(travel).1.id ?? 0
        var best=CGFloat.infinity, target:Outline?, distance:CGFloat=0
        for path in paths {
            var start:CGFloat=0
            for w in path.walls {
                defer { start+=w.length }
                if let id { if w.id != id { continue } }
                else if w.id==attached || w.id==0 { continue }
                let q=w.point(w.length/2)
                let score=hypot(q.x-old.x,q.y-old.y)+(w.floor ? 0:80)+max(0,crawlWidth-w.length)
                if score<best { best=score; target=path; distance=start+w.length/2 }
            }
        }
        if target==nil && id==nil { return }
        if let target { route=target; travel=distance }
        else if fallback { route=nil; edge=surfaces[0]; travel=track.core.width/2 }
        else { locate(windows[id ?? 0]?.midPoint ?? surfaces[0].midPoint,limit:.infinity) }
        hopStart=window.frame.midPoint; hopTime=lastTime
        if !surfaces[0].contains(hopStart) { hopStart=surfaces[0].midPoint }
        resetSprite(); mode="hop"
        nextHop=lastTime+Double.random(in:14...26)
    }
    func hop() {
        let t=min(1,(lastTime-hopTime)/0.55)
        let p=currentPose.center
        let f=t*t*(3-2*t)
        let x=hopStart.x+(p.x-hopStart.x)*f
        let y=hopStart.y+(p.y-hopStart.y)*f+sin(.pi*t)*min(75,crawlHeight)
        setWindowFrame(CGRect(x:x-crawlWidth/2,y:y-crawlHeight/2,width:crawlWidth,height:crawlHeight).keptInside(surfaces[0]))
        if t>=1 { attachNear(p,maxDistance:.infinity) }
    }
}
