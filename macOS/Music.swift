import ScreenCaptureKit
import Foundation
import CoreMedia
import CoreGraphics

struct Pulse {
    var history=[Double]()
    var previous=0.0, bpm=0.0, phase=0.0, energetic=0, quiet=0
    var active=false, hits=[Int](), tick=0
    // One sample per 10 ms. Correlate positive energy changes over eight seconds.
    mutating func push(_ level:Double) {
        tick+=1
        let onset=max(0,level-previous)
        if onset>0.0006 && onset>previous*0.32 && tick-(hits.last ?? -100)>14 {
            hits.append(tick)
            if hits.count>12 { hits.removeFirst() }
        }
        hits.removeAll{tick-$0>300}
        previous=level
        history.append(onset)
        if history.count>800 { history.removeFirst() }
        if level>0.001 {
            energetic=min(120,energetic+1); quiet=0
        } else { quiet+=1; energetic=max(0,energetic-1) }
        if energetic>=85 || (hits.count>=4 && tick-(hits.last ?? 0)<20) { active=true }
        if quiet>140 { active=false; bpm=0; history.removeAll(); hits.removeAll(); return }
        phase+=bpm/6000
        guard history.count>=235, onset>0.00045,
              onset >= (history.suffix(25).max() ?? 0) else { return }
        var best=0.16, lag=0
        for k in 33...100 {
            var sum=0.0, power=0.0, old=0.0
            for i in k..<history.count {
                let v=history[i], u=history[i-k]
                let smoothed=max(u,max(history[max(0,i-k-1)],history[i-k+1])*0.78)
                sum+=v*smoothed; power+=v*v; old+=u*u
            }
            let score=sum/sqrt(max(1e-14,power*old))*(1-0.001*abs(Double(k)-50))
            if score>best { best=score; lag=k }
        }
        if lag>0 {
            let target=6000/Double(lag)
            if abs(target-bpm)>6 { bpm=target }
            else { bpm+=0.2*(target-bpm); phase+=0.15*(phase.rounded()-phase) }
        }
    }
}
final class Music: NSObject, SCStreamOutput, SCStreamDelegate {
    private var stream:SCStream?
    private let queue=DispatchQueue(label:"pet.audio")
    private var analyzer=PCMAnalyzer(), generation=0
    private var started=0.0, retries=0
    private var connected=false
    private var listening=false, wantsBeat=false, gate=PlaybackGate()
    private var lastPoll=0.0, lastBuffer=0.0, pollingPlayback=false
    private var lastPush=0.0, lastPublishedActive=false, lastPublishedBPM=0.0
    private var issue=""
    func check(_ now:Double) {
        guard listening else { return }
        if connected && now-lastBuffer<1 { return }
        if now-lastPoll<0.2 || pollingPlayback { return }
        lastPoll=now
        pollingPlayback=true
        let token=generation
        queue.async { [weak self] in
            let running=Playback.running()
            DispatchQueue.main.async {
                guard let self else { return }
                self.pollingPlayback=false
                guard self.listening, self.generation==token else { return }
                if self.connected && now-self.lastBuffer<1 { return }
                self.gate.update(running,at:now)
                self.active=self.gate.playing; self.stamp=now; self.bpm=0
                let state=self.active ? "正在律动":"等待播放"
                self.message=self.issue.isEmpty ? "基础模式 · "+state : self.issue+" · "+state
                if self.connected && now-max(self.lastBuffer,self.started)>5 {
                    if self.retries<2 && CGPreflightScreenCaptureAccess() {
                        self.retries+=1; self.startStream()
                    } else { self.fallback("音频中断，使用基础模式") }
                }
            }
        }
    }
    private func fallback(_ reason:String) {
        connected=false
        let old=stream
        stream=nil
        old?.stopCapture(completionHandler:nil)
        issue=reason
        message=reason
        bpm=0
    }
    var active=false, bpm=0.0, phase=0.0, stamp=0.0
    var message="音乐律动已关闭"
    func enable(_ value:Bool, beat:Bool, userRequested:Bool=false) {
        generation+=1
        listening=value; wantsBeat=beat
        retries=0; gate=PlaybackGate()
        active=false; stamp=0
        fallback("")
        message=value ? "基础模式 · 等待播放":"音乐律动已关闭"
        guard value && beat else { return }
        guard userRequested || CGPreflightScreenCaptureAccess() else {
            issue="BPM 未授权，使用基础模式"
            return
        }
        startStream()
    }
    private func startStream() {
        generation+=1
        let token=generation
        fallback("正在连接 BPM")
        lastBuffer=0
        queue.async { self.analyzer=PCMAnalyzer() }
        Task { @MainActor in
            do {
                let content=try await SCShareableContent.excludingDesktopWindows(true,onScreenWindowsOnly:true)
                guard token==generation else { return }
                guard let display=content.displays.first else { fallback("没有显示器，使用基础模式"); return }
                let config=SCStreamConfiguration()
                config.capturesAudio=true
                config.excludesCurrentProcessAudio=true
                config.sampleRate=48000; config.channelCount=2
                config.width=16; config.height=16
                config.minimumFrameInterval=CMTime(value:1,timescale:1)
                let filter=SCContentFilter(display:display,excludingWindows:[])
                let input=SCStream(filter:filter,configuration:config,delegate:self)
                try input.addStreamOutput(self,type:.audio,sampleHandlerQueue:queue)
                stream=input
                try await input.startCapture()
                guard token==generation else { try? await input.stopCapture(); return }
                started=ProcessInfo.processInfo.systemUptime; connected=true; issue=""
                message="已连接 · 等待系统播放声音"
            } catch {
                if token==generation { fallback("BPM 连接失败，使用基础模式") }
            }
        }
    }
    func stream(_ stream:SCStream,didStopWithError error:Error) {
        DispatchQueue.main.async {
            guard self.stream === stream else { return }
            self.fallback("BPM 断开，使用基础模式")
            let token=self.generation
            DispatchQueue.main.asyncAfter(deadline:.now()+2) {
                guard self.generation==token, self.listening, self.wantsBeat,
                      self.retries<2, CGPreflightScreenCaptureAccess() else { return }
                self.retries+=1
                self.startStream()
            }
        }
    }
    func stream(_ stream:SCStream,didOutputSampleBuffer buffer:CMSampleBuffer,of type:SCStreamOutputType) {
        guard type == .audio,let fmt=buffer.formatDescription?.audioStreamBasicDescription else { return }
        do {
            try buffer.withAudioBufferList { list,_ in
                analyzer.consume(list,frames:buffer.numSamples,format:fmt)
            }
        } catch { return }
        let pulse=analyzer.pulse
        let playing=pulse.active, rate=pulse.bpm, clock=pulse.phase
        let now=ProcessInfo.processInfo.systemUptime
        guard playing != lastPublishedActive || abs(rate-lastPublishedBPM)>0.8 || now-lastPush>=0.08 else { return }
        lastPush=now; lastPublishedActive=playing; lastPublishedBPM=rate
        DispatchQueue.main.async {
            guard self.stream === stream else { return }
            self.active=playing; self.bpm=rate; self.phase=clock
            self.stamp=now
            self.lastBuffer=now
            self.message=playing ? (rate>0 ? "正在播放 · \(Int(rate.rounded())) BPM":"正在播放 · 正在估算节拍"):"等待持续音频"
        }
    }
}

struct PCMAnalyzer {
    var pulse=Pulse(), count=0, sum=0.0, bass=0.0, low=0.0
    mutating func consume(_ list:UnsafeMutableAudioBufferListPointer, frames:Int,format:AudioStreamBasicDescription) {
        let rate=format.mSampleRate
        guard rate>0, frames>0 else { return }
        let channels=list.reduce(0){$0+Int($1.mNumberChannels)}
        guard channels>0 else { return }
        var mix=[Double](repeating:0,count:frames)
        for channel in list {
            guard let data=channel.mData else { continue }
            let stride=Int(channel.mNumberChannels)
            guard stride>0 else { continue }
            let bytes=Int(channel.mDataByteSize)
            for i in 0..<min(frames*stride,bytes/max(1,Int(format.mBitsPerChannel)/8)) {
                let v:Double
                if format.mBitsPerChannel==32 && format.mFormatFlags & kAudioFormatFlagIsFloat != 0 {
                    v=Double(data.assumingMemoryBound(to:Float.self)[i])
                } else if format.mBitsPerChannel==16 {
                    v=Double(data.assumingMemoryBound(to:Int16.self)[i])/32768
                } else { return }
                mix[i/stride]+=v/Double(channels)
            }
        }
        let alpha=1-exp(-2*Double.pi*180/rate)
        for v in mix {
            low+=alpha*(v-low)
            sum+=v*v; bass+=low*low; count+=1
            if count>=Int((rate/100).rounded()) {
                pulse.push(sqrt(sum/Double(count))+1.8*sqrt(bass/Double(count)))
                count=0; sum=0; bass=0
            }
        }
    }
}
