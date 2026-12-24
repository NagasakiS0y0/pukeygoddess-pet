import Foundation

enum UpdateCheckResult {
    case upToDate(current: String)
    case updateAvailable(latestTag: String, version: String, url: URL)
    case failed(String)
}

enum AppUpdater {
    static let releasesPageURL = URL(string: "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases")!

    static var currentVersion: String {
        (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "1.6.0"
    }

    /// Manual-only check against GitHub's public Releases HTML pages, avoiding api.github.com 403 rate limits.
    /// Windows releases share the list, so the newest Mac release may not be on the first page.
    static func checkForUpdates(completion: @escaping (UpdateCheckResult) -> Void) {
        check(page: 1) { result in DispatchQueue.main.async { completion(result) } }
    }

    private static let lastPage = 5

    private static func check(page: Int, completion: @escaping (UpdateCheckResult) -> Void) {
        let url = URL(string: "\(releasesPageURL.absoluteString)?page=\(page)")!
        var req = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 12)
        req.setValue("PukeyGoddessPet-macOS/\(currentVersion)", forHTTPHeaderField: "User-Agent")

        URLSession.shared.dataTask(with: req) { data, response, error in
            if let error { completion(.failed("检查失败：\(error.localizedDescription)")); return }
            guard let http = response as? HTTPURLResponse, (200..<400).contains(http.statusCode),
                  let data, let html = String(data: data, encoding: .utf8) else {
                let code = (response as? HTTPURLResponse)?.statusCode ?? 0
                completion(.failed("GitHub 返回状态 \(code)，请稍后重试"))
                return
            }
            if let result = evaluate(html, current: currentVersion) { completion(result) }
            else if page < lastPage && html.contains("/pukeygoddess-pet/releases/tag/") { check(page: page + 1, completion: completion) }
            else { completion(.failed("没有找到 Mac 版本，请点击 Releases 查看")) }
        }.resume()
    }

    /// Nil when the page lists no Mac release, which is not the same as being up to date.
    static func evaluate(_ html: String, current: String) -> UpdateCheckResult? {
        guard let best = extractMacTags(from: html).max(by: { compareVersions($0.version, $1.version) < 0 }) else { return nil }
        guard compareVersions(best.version, current) > 0 else { return .upToDate(current: current) }
        let url = URL(string: "\(releasesPageURL.absoluteString)/tag/\(best.tag)") ?? releasesPageURL
        return .updateAvailable(latestTag: best.tag, version: best.version, url: url)
    }

    static func extractMacTags(from html: String) -> [(tag: String, version: String)] {
        guard let regex = try? NSRegularExpression(pattern: #"/NagasakiS0y0/pukeygoddess-pet/releases/tag/(mac-v([0-9]+\.[0-9]+\.[0-9]+))"#) else {
            return []
        }
        let range = NSRange(html.startIndex..., in: html)
        var seen = Set<String>()
        var out: [(String, String)] = []
        for m in regex.matches(in: html, range: range) {
            guard m.numberOfRanges >= 3,
                  let r1 = Range(m.range(at: 1), in: html),
                  let r2 = Range(m.range(at: 2), in: html) else { continue }
            let tag = String(html[r1])
            if seen.insert(tag).inserted {
                out.append((tag, String(html[r2])))
            }
        }
        return out
    }

    static func compareVersions(_ a: String, _ b: String) -> Int {
        let pa = a.split(separator: ".").compactMap { Int($0) }
        let pb = b.split(separator: ".").compactMap { Int($0) }
        let n = max(pa.count, pb.count)
        for i in 0..<n {
            let va = i < pa.count ? pa[i] : 0
            let vb = i < pb.count ? pb[i] : 0
            if va != vb { return va < vb ? -1 : 1 }
        }
        return 0
    }
}
