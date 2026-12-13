import ScreenCaptureKit
import Foundation
import CoreMedia
import CoreGraphics

import Accelerate

// Swift port of the tempo histogram and phase comb in Native/BeatSyncEngine.cs.
// Time is measured in sample hops so callback scheduling jitter cannot shift the beat.
struct Pulse {
    private var history=[Double](), recent=[Double]()
    private var votes=Array(repeating:0.0,count:165)
    private var weight=0.0, previous=0.0, energetic=0, quiet=0, estimates=0, mismatch=0
    private var hits=[Int](), tick=0, correction=0.0
    private(set) var bpm=0.0, phase=0.0, active=false

    mutating func push(_ level:Double, flux:Double?=nil, rate:Double=100) {
        tick+=1
        let onset=max(0,level-previous)
        previous=level
        if onset>0.0006 && onset>(level-onset)*0.32 && tick-(hits.last ?? -100)>14 {
            hits.append(tick)
        }
        hits.removeAll{tick-$0>Int(rate*3)}
        if level>0.001 {
            energetic=min(120,energetic+1); quiet=0
        } else { quiet+=1; energetic=max(0,energetic-1) }
        if energetic>=80 || hits.count>=4 { active=true }
        if quiet>Int(0.75*rate) {
            if !history.isEmpty {
                history.removeAll(); recent.removeAll(); hits.removeAll()
                votes=Array(repeating:0,count:165); weight=0; mismatch=0
                bpm=0; phase=0; correction=0; estimates=0
            }
            if quiet>Int(1.4*rate) { active=false }
            return
        }
        let adjust=correction*0.1
        phase+=bpm/(60*rate)+adjust
        correction-=adjust
        let raw=flux ?? onset
        recent.append(raw)
        if recent.count>28 { recent.removeFirst() }
        history.append(max(0,raw-1.15*recent.reduce(0,+)/Double(recent.count)))
        if history.count>560 { history.removeFirst() }
        estimates+=1
        guard estimates>=30, history.count>=210 else { return }
        estimates=0
        estimate(rate)
    }

    private mutating func estimate(_ rate:Double) {
        let n=history.count
        // Cache each integer autocorrelation lag shared by multiple half-BPM bins.
        var cache=[Int:Double]()
        func correlation(_ delay:Double)->Double {
            let d=Int(delay.rounded())
            guard d>1 && d<n-20 else { return 0 }
            if let v=cache[d] { return v }
            var sum=0.0
            for i in d..<n { sum+=history[i]*history[i-d] }
            let v=sum/Double(n-d)
            cache[d]=v
            return v
        }
        var scores=Array(repeating:0.0,count:votes.count)
        for i in scores.indices {
            let tempo=76+Double(i)*0.5
            let lag=rate*60/tempo
            let prior=log(tempo/118)/0.48
            let score=correlation(lag)+0.72*correlation(2*lag)+0.45*correlation(3*lag)
            scores[i]=score*(0.76+0.24*exp(-0.5*prior*prior))
        }
        let peak=scores.max()!
        let mean=scores.reduce(0,+)/Double(scores.count)
        guard mean>1e-10, peak>mean else { return }
        let confidence=min(1,max(0,(peak/mean-1.32)/1.45))
        let candidate=76+Double(scores.firstIndex(of:peak)!)*0.5
        if bpm>0 && confidence>=0.42 && abs(candidate-bpm)>5 {
            mismatch+=1
            if mismatch>=8 {
                votes=Array(repeating:0,count:165); weight=0; bpm=0; mismatch=0
            }
        } else { mismatch=0 }
        guard confidence>=0.22 else { return }
        for i in votes.indices {
            let v=max(0,(scores[i]-mean)/(peak-mean))
            votes[i]=votes[i]*0.985+v*v*confidence
        }
        weight=weight*0.985+confidence
        let winner=votes.max()!
        guard weight>=1.25, winner*Double(votes.count)>3.575*votes.reduce(0,+) else { return }
        let k=votes.firstIndex(of:winner)!
        var offset=0.0
        if k>0 && k+1<votes.count {
            let left=votes[k-1], right=votes[k+1]
            let curvature=left-2*winner+right
            if abs(curvature)>1e-9 { offset=max(-0.5,min(0.5,0.5*(left-right)/curvature)) }
        }
        let exact=76+(Double(k)+offset)*0.5
        let initial=bpm==0
        bpm=initial ? exact:bpm+(exact-bpm)*(abs(exact-bpm)<=2.5 ? 0.12:0.22)
        let period=rate*60/bpm
        var best=0.0, measured=0.0
        for p in 0..<Int(period.rounded()) {
            var score=0.0, w=1.0
            for m in 0..<8 {
                let j=n-1-p-Int((Double(m)*period).rounded())
                if j<0 { break }
                var value=history[j]
                if j>0 { value+=0.35*history[j-1] }
                if j+1<n { value+=0.35*history[j+1] }
                score+=w*value; w*=0.84
            }
            if score>best { best=score; measured=Double(p)/period }
        }
        let error=measured-phase
        if initial { phase=measured; correction=0 }
        else { correction=0.24*(error-error.rounded()) }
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

final class PCMAnalyzer {
    var pulse=Pulse()
    private let plan=vDSP_DFT_zop_CreateSetupD(nil,1024,.FORWARD)
    private let hann=(0..<1024).map { 0.5-0.5*cos(2*Double.pi*Double($0)/1023) }
    private var ring=[Double](repeating:0,count:1024), index=0, energy=0.0
    private var input=[Double](repeating:0,count:1024), zeros=[Double](repeating:0,count:1024)
    private var real=[Double](repeating:0,count:1024), imag=[Double](repeating:0,count:1024)
    private var last=[Double](repeating:0,count:512), sampleRate=0.0
    deinit { if let plan { vDSP_DFT_DestroySetupD(plan) } }

    func feed(_ mix:[Double], rate:Double) {
        if rate != sampleRate {
            sampleRate=rate; pulse=Pulse(); index=0; energy=0
            ring=Array(repeating:0,count:1024); last=Array(repeating:0,count:512)
        }
        for v in mix {
            ring[index]=v; index=(index+1)&1023; energy+=v*v
            guard index%512==0 else { continue }
            let rms=sqrt(energy/512)
            energy=0
            guard let plan else { pulse.push(rms,rate:rate/512); continue }
            for i in 0..<1024 { input[i]=ring[(index+i)&1023]*hann[i] }
            vDSP_DFT_ExecuteD(plan,input,zeros,&real,&imag)
            var flux=0.0
            for k in 1...min(511,max(1,Int(7500*1024/rate))) {
                let mag=log1p(12*hypot(real[k],imag[k]))
                let hz=Double(k)*rate/1024
                let weight=hz<=180 ? 2.8:(hz<=500 ? 1.4:(hz>=1800 ? 0.55:0.4))
                flux+=max(0,mag-last[k])*weight
                last[k]=mag
            }
            pulse.push(rms,flux:flux,rate:rate/512)
        }
    }
    func consume(_ list:UnsafeMutableAudioBufferListPointer, frames:Int,format:AudioStreamBasicDescription) {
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
        feed(mix,rate:rate)
    }
}
