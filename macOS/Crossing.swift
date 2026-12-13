import AppKit

extension PetApp {
    func considerCrossing() {
        guard enabled("cross"), !paused, !settings.hidden, mode=="crawl", !fullscreen || !settings.hideFullscreen,
              NSEvent.pressedMouseButtons==0, NSScreen.screens.count>1 else { return }
        let current=currentScreen()
        let neighbors=NSScreen.screens.filter { Seam(current.frame,$0.frame) != nil }
        let touching=neighbors.first { Seam(current.frame,$0.frame)!.touches(window.frame,surfaces[0]) }
        let entering=touching != nil && !atSeam
        atSeam=touching != nil
        guard lastTime>=crossAfter else { return }
        // A closed route around an interior window may never touch a screen edge.
        guard entering || (!atSeam && lastTime>=exploreAt) else { return }
        exploreAt=lastTime+Double.random(in:35...60)
        crossAfter=lastTime+6
        guard Bool.random(), let target=touching ?? neighbors.randomElement() else { return }
        cross(to:target)
    }
    @objc func nextDisplay() {
        guard mode != "closing",let target=NSScreen.screens.first(where:{$0 != currentScreen()}) else { return }
        cross(to:target,manual:true)
    }
    func cross(to screen:NSScreen,manual:Bool=false) {
        let source=currentScreen()
        let p=window.frame.midPoint
        let area=screen.visibleFrame.insetBy(dx:3,dy:3)
        let q=Seam(source.frame,screen.frame)?.arrival(p,area,crawlHeight/2) ?? area.midPoint
        let old=mode
        mode="cross"; followAt=0
        scan(on:screen)
        if fullscreen && settings.hideFullscreen && !manual {
            scan(on:source); mode=old; return
        }
        if manual { settings.hidden=false; settings.save() }
        attachNear(q,maxDistance:.infinity)
        atSeam=true
        crossAfter=lastTime+10
        nextHop=lastTime+15
        exploreAt=lastTime+Double.random(in:35...60)
    }
}
