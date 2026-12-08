# MouseBridge demo videos

This directory contains two vertical concept videos for MouseBridge v0.3.5:

| Language | Video | Duration | Covers | Platform copy |
|---|---|---:|---|---|
| Chinese | `zh/mousebridge-zh-1080x1920.mp4` | 48.6 s | `zh/mousebridge-zh-cover-3x4.png` (1080×1440), `zh/mousebridge-zh-cover-9x16.png` (1080×1920) | `zh/mousebridge-zh.md` |
| English | `en/mousebridge-en-1080x1920.mp4` | 40.6 s | `en/mousebridge-en-cover-3x4.png` (1080×1440), `en/mousebridge-en-cover-9x16.png` (1080×1920) | `en/mousebridge-en.md` |

## Technical details

- Video: H.264 High, 1080×1920, 30 fps, yuv420p, AAC stereo 48 kHz, `+faststart`.
- Chinese narration: `zh-CN-XiaoxiaoNeural` via Edge neural TTS, lightly time-compressed.
- English narration: `en-US-AndrewNeural` via Edge neural TTS, lightly time-compressed.
- Music: an original soft pad generated locally for these videos; no third-party track is used.
- Subtitles are burned into the picture. The narration is AI-generated.

## Privacy and accuracy

- All device cards, file names, pairing codes, and UI in the videos are fictional concept art.
- No real desktop, account name, computer name, LAN IP, certificate fingerprint, or file content appears.
- The video states the preview limits: Windows host only, macOS client implemented but still needs real-device regression testing, and no production release.
- The English copy intentionally says “source” rather than “open source”: the repository is public, but no license has been declared.

## Rebuilding

The videos were rendered from HTML/CSS with headless Chrome, then encoded with FFmpeg. The generated deliverables are checked in; the render templates are not required to use or publish the videos.

If you change claims, features, or the GitHub URL, update both language versions and their platform copy together.
