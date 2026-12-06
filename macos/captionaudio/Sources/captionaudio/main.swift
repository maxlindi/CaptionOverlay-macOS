// captionaudio: audio capture helper for CaptionOverlay (macOS 13+).
//
//   captionaudio system            all system audio (everything you hear)
//   captionaudio app <bundleId>    only the audio of one app
//   captionaudio mic               default microphone
//   captionaudio list-apps         running apps as JSON lines: {"id":"...","name":"..."}
//   captionaudio check             exit 0 if screen/audio capture is permitted
//
// Capture modes write one JSON header line to stdout ({"rate":48000,"channels":2}), then raw
// interleaved little-endian float32 samples until stdin closes or the process is terminated.
// Diagnostics go to stderr, one line each, prefixed "status:" or "error:".

import AVFoundation
import Foundation
import ScreenCaptureKit

setvbuf(stdout, nil, _IOFBF, 1 << 16)

func log(_ prefix: String, _ message: String) {
    FileHandle.standardError.write(Data("\(prefix): \(message)\n".utf8))
}

func fail(_ message: String, code: Int32 = 1) -> Never {
    log("error", message)
    exit(code)
}

let arguments = CommandLine.arguments
guard arguments.count >= 2 else { fail("usage: captionaudio system|app <bundleId>|mic|list-apps|check", code: 64) }
let mode = arguments[1]

let sampleRate = 48000
let channelCount = 2

func writeHeader() {
    FileHandle.standardOutput.write(Data("{\"rate\":\(sampleRate),\"channels\":\(channelCount)}\n".utf8))
}

// Shut down when the parent app closes our stdin (or dies).
func watchParent() {
    DispatchQueue.global(qos: .utility).async {
        while FileHandle.standardInput.availableData.count > 0 {}
        exit(0)
    }
}

final class StreamOutput: NSObject, SCStreamOutput, SCStreamDelegate {
    // Diagnostics (read from a timer on another queue; races are harmless).
    var audioBuffers = 0
    var videoBuffers = 0
    var peak: Float = 0

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        if type == .screen { videoBuffers += 1; return }
        audioBuffers += 1
        guard type == .audio, sampleBuffer.isValid, CMSampleBufferGetNumSamples(sampleBuffer) > 0 else { return }
        var sizeNeeded = 0
        CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(
            sampleBuffer, bufferListSizeNeededOut: &sizeNeeded, bufferListOut: nil, bufferListSize: 0,
            blockBufferAllocator: nil, blockBufferMemoryAllocator: nil, flags: 0, blockBufferOut: nil)
        let raw = UnsafeMutableRawPointer.allocate(byteCount: sizeNeeded, alignment: MemoryLayout<AudioBufferList>.alignment)
        defer { raw.deallocate() }
        let list = raw.bindMemory(to: AudioBufferList.self, capacity: 1)
        var block: CMBlockBuffer?
        let status = CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(
            sampleBuffer, bufferListSizeNeededOut: nil, bufferListOut: list, bufferListSize: sizeNeeded,
            blockBufferAllocator: nil, blockBufferMemoryAllocator: nil, flags: 0, blockBufferOut: &block)
        guard status == noErr else { return }
        // ScreenCaptureKit delivers planar float32 (one buffer per channel): interleave.
        let buffers = UnsafeMutableAudioBufferListPointer(list)
        guard buffers.count > 0 else { return }
        let frames = Int(buffers[0].mDataByteSize) / MemoryLayout<Float>.size / (buffers.count == 1 ? channelCount : 1)
        var out = [Float](repeating: 0, count: frames * channelCount)
        if buffers.count >= channelCount {
            for c in 0..<channelCount {
                guard let data = buffers[c].mData?.assumingMemoryBound(to: Float.self) else { return }
                for i in 0..<frames { out[i * channelCount + c] = data[i] }
            }
        } else if let data = buffers[0].mData?.assumingMemoryBound(to: Float.self) {
            for i in 0..<(frames * channelCount) { out[i] = data[i] } // already interleaved
        }
        for v in out { let a = abs(v); if a > peak { peak = a } }
        out.withUnsafeBytes { FileHandle.standardOutput.write(Data($0)) }
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        fail("capture stopped: \(error.localizedDescription)", code: 2)
    }
}

func runStream(filterApp bundleId: String?) async {
    let content: SCShareableContent
    do {
        content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
    } catch {
        fail("permission: Screen & System Audio Recording is not allowed (\(error.localizedDescription))", code: 3)
    }
    guard let display = content.displays.first else { fail("no display found") }
    let filter: SCContentFilter
    if let bundleId {
        guard let app = content.applications.first(where: { $0.bundleIdentifier == bundleId }) else {
            fail("app-not-running: \(bundleId)", code: 4)
        }
        filter = SCContentFilter(display: display, including: [app], exceptingWindows: [])
    } else {
        filter = SCContentFilter(display: display, excludingApplications: [], exceptingWindows: [])
    }
    let config = SCStreamConfiguration()
    config.capturesAudio = true
    config.excludesCurrentProcessAudio = true
    config.sampleRate = sampleRate
    config.channelCount = channelCount
    // Audio only: the smallest possible video surface, very low frame rate.
    config.width = 2
    config.height = 2
    config.minimumFrameInterval = CMTime(value: 1, timescale: 1)
    let output = StreamOutput()
    let stream = SCStream(filter: filter, configuration: config, delegate: output)
    activeStream = stream   // keep it alive: a local would be released when this function returns and capture would stop
    activeOutput = output
    do {
        try stream.addStreamOutput(output, type: .audio, sampleHandlerQueue: DispatchQueue(label: "captionaudio.audio"))
        // A (tiny) video output as well: audio-only streams deliver no audio on some macOS versions.
        try stream.addStreamOutput(output, type: .screen, sampleHandlerQueue: DispatchQueue(label: "captionaudio.video"))
        try await stream.startCapture()
    } catch {
        fail("permission: capture could not start (\(error.localizedDescription))", code: 3)
    }
    writeHeader()
    log("status", "capturing")
    watchParent()
    let timer = DispatchSource.makeTimerSource(queue: DispatchQueue.global(qos: .utility))
    timer.schedule(deadline: .now() + 2, repeating: 2)
    timer.setEventHandler {
        log("status", "audio buffers \(output.audioBuffers), video frames \(output.videoBuffers), peak \(output.peak)")
        output.peak = 0
    }
    timer.resume()
    keepAlive = timer
}

var keepAlive: DispatchSourceTimer?
var activeStream: SCStream?
var activeOutput: StreamOutput?

func runMicrophone() {
    switch AVCaptureDevice.authorizationStatus(for: .audio) {
    case .notDetermined:
        let semaphore = DispatchSemaphore(value: 0)
        AVCaptureDevice.requestAccess(for: .audio) { _ in semaphore.signal() }
        semaphore.wait()
    default: break
    }
    guard AVCaptureDevice.authorizationStatus(for: .audio) == .authorized else {
        fail("permission: microphone access is not allowed", code: 3)
    }
    let engine = AVAudioEngine()
    let input = engine.inputNode
    let target = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: Double(sampleRate),
                               channels: AVAudioChannelCount(channelCount), interleaved: true)!
    let source = input.outputFormat(forBus: 0)
    guard let converter = AVAudioConverter(from: source, to: target) else { fail("microphone format not supported") }
    input.installTap(onBus: 0, bufferSize: 4096, format: source) { buffer, _ in
        let capacity = AVAudioFrameCount(Double(buffer.frameLength) * target.sampleRate / source.sampleRate) + 16
        guard let converted = AVAudioPCMBuffer(pcmFormat: target, frameCapacity: capacity) else { return }
        var consumed = false
        converter.convert(to: converted, error: nil) { _, status in
            if consumed { status.pointee = .noDataNow; return nil }
            consumed = true
            status.pointee = .haveData
            return buffer
        }
        guard converted.frameLength > 0, let data = converted.floatChannelData?[0] else { return }
        FileHandle.standardOutput.write(Data(bytes: data, count: Int(converted.frameLength) * channelCount * MemoryLayout<Float>.size))
    }
    do { try engine.start() } catch { fail("microphone could not start: \(error.localizedDescription)") }
    writeHeader()
    log("status", "capturing")
    watchParent()
}

switch mode {
case "list-apps":
    Task {
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
            let apps = content.applications
                .filter { !$0.bundleIdentifier.isEmpty && !$0.applicationName.isEmpty }
                .sorted { $0.applicationName.localizedCaseInsensitiveCompare($1.applicationName) == .orderedAscending }
            for app in apps {
                let line = try JSONSerialization.data(withJSONObject: ["id": app.bundleIdentifier, "name": app.applicationName])
                FileHandle.standardOutput.write(line + Data("\n".utf8))
            }
            exit(0)
        } catch {
            fail("permission: \(error.localizedDescription)", code: 3)
        }
    }
    RunLoop.main.run()
case "check":
    exit(CGPreflightScreenCaptureAccess() ? 0 : 3)
case "system":
    Task { await runStream(filterApp: nil) }
    RunLoop.main.run()
case "app":
    guard arguments.count >= 3 else { fail("usage: captionaudio app <bundleId>", code: 64) }
    Task { await runStream(filterApp: arguments[2]) }
    RunLoop.main.run()
case "mic":
    runMicrophone()
    RunLoop.main.run()
default:
    fail("unknown mode \(mode)", code: 64)
}
