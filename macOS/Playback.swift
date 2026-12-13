import CoreAudio
import Foundation

enum Playback {
    private static func read(_ id:AudioObjectID,_ key:AudioObjectPropertySelector)->UInt32? {
        var address=AudioObjectPropertyAddress(mSelector:key,mScope:kAudioObjectPropertyScopeGlobal,mElement:kAudioObjectPropertyElementMain)
        var result:UInt32=0, size:UInt32=4
        guard AudioObjectGetPropertyData(id,&address,0,nil,&size,&result)==noErr else { return nil }
        return result
    }
    static func running()->Bool {
        let system=AudioObjectID(kAudioObjectSystemObject)
        if #available(macOS 14.2,*) {
            var address=AudioObjectPropertyAddress(mSelector:kAudioHardwarePropertyProcessObjectList,mScope:kAudioObjectPropertyScopeGlobal,mElement:kAudioObjectPropertyElementMain)
            var bytes:UInt32=0
            if AudioObjectGetPropertyDataSize(system,&address,0,nil,&bytes)==noErr && bytes>=4 {
                var ids=[AudioObjectID](repeating:0,count:Int(bytes)/4)
                if AudioObjectGetPropertyData(system,&address,0,nil,&bytes,&ids)==noErr {
                    var readable=false
                    for id in ids.prefix(Int(bytes)/4) {
                        if let playing=read(id,kAudioProcessPropertyIsRunningOutput) {
                            readable=true
                            if playing != 0 { return true }
                        }
                    }
                    if readable { return false }
                }
            }
        }
        guard let device=read(system,kAudioHardwarePropertyDefaultOutputDevice) else { return false }
        return read(device,kAudioDevicePropertyDeviceIsRunningSomewhere)==1
    }
}

struct PlaybackGate {
    private var since:Double?, last:Double?
    private(set) var playing=false
    mutating func update(_ running:Bool, at now:Double) {
        if running {
            if since==nil { since=now }
            last=now
            if now-(since ?? now)>=0.7 { playing=true }
        } else {
            since=nil
            if now-(last ?? now)>1 { playing=false }
        }
    }
}
