# VideoTexter (비디오 텍스터)

> **버전**: `v1.2.0` · **플랫폼**: macOS (Apple Silicon `osx-arm64`) · Windows (`win-x64`)  
> OpenAI Whisper (`Whisper.net 1.9.1` / `whisper.cpp 1.8.5`)와 FFmpeg를 내장한 **완전 로컬(오프라인) 영상·음성 텍스트 변환 데스크톱 앱**입니다.

---

## 주요 기능

- **다양한 미디어 입력 & Drag & Drop**
  - 영상(`.mp4`, `.mkv`, `.mov`, `.avi`, `.webm`) 및 음성(`.mp3`, `.m4a`, `.wav`, `.flac`, `.ogg`, `.aac`) 파일·폴더 드래그 앤 드롭 일괄 등록
- **마이크 직접 녹음**
  - macOS(`avfoundation`) / Windows(`dshow`) 장치 선택 및 AAC 128k `.m4a` 녹음 후 대기열 자동 등록 (출력 폴더 미지정 시 `~/Documents/VideoTexter/Recordings` 사용)
- **모델 관리 & 양자화/로컬 모델 지원**
  - HuggingFace(`ggerganov/whisper.cpp`) 모델 원클릭 다운로드·취소·삭제
  - `large-v3-turbo-q5_0` (~574MB), `large-v3-turbo-q8_0` (~874MB) 양자화 모델 지원
  - **로컬 추가**: 한국어 파인튜닝 GGML 모델 등 보유한 `.bin` 파일 직접 가져오기
- **Silero VAD 무음 필터**
  - `ggml-silero-v6.2.0.bin` 기반으로 발화 구간만 추출하여 무음 환각 감소 및 긴 영상 처리 속도 향상 (`VAD 받기` 원클릭 다운로드)
- **다국어 · 번역 · 성능 옵션**
  - 언어 선택(`auto` 자동 감지, `ko`, `en`, `ja`, `zh`), 영어 번역(`WithTranslate`), CPU 스레드 수 조정, macOS `Metal GPU (실험적)` 옵션
- **출력 포맷 & 파일 충돌 정책**
  - `.srt` (24시간 이상 타임스탬프 지원), `.txt`, `.vtt` (WebVTT), `.json` 선택 출력
  - 기존 파일 충돌 정책: `기존 파일 보존(실패)`, `자동 번호 붙이기(_1)`, `덮어쓰기`
- **대기열 제어 & 실시간 미리보기 UI**
  - 좌(대기열) / 우(전사 결과 미리보기 · 검색 · TXT/SRT 복사 · 시스템 로그) 분할 레이아웃
  - 실행 중 작업 즉시 취소, 실패/취소 작업 재시도, 대기열 순서 이동(`↑`/`↓`), 완료 파일 열기(Finder / Explorer)
  - 사용자 설정 및 창 크기 자동 저장(`LocalApplicationData/VideoTexter/settings.json`)

---

## 다운로드 및 실행

최신 독립 실행 패키지는 [GitHub Releases](https://github.com/frod2793/VideoToTexter/releases/latest)에서 받을 수 있습니다. (.NET 런타임과 FFmpeg가 포함되어 있어 별도 설치가 필요하지 않습니다.)

### macOS (Apple Silicon `osx-arm64`)
1. `VideoTexter_Standalone_osx-arm64.zip` 다운로드 후 압축 해제
2. ad-hoc 서명 앱이므로 최초 실행 시 Gatekeeper 경고가 나타나면 터미널에서 아래 명령 실행 후 `VideoTexter.app` 실행:
   ```bash
   xattr -dr com.apple.quarantine VideoTexter.app
   ```

### Windows (`win-x64`)
1. `VideoTexter_Standalone_win-x64.zip` 다운로드 후 압축 해제
2. 폴더 내 `VideoToText.Avalonia.exe` 실행

---

## 지원 Whisper 모델

다운로드한 모델은 `LocalApplicationData/VideoTexter/Models`에 저장되며, 앱 번들 내 `Models` 폴더도 읽기 전용 레거시 경로로 지원합니다.

| 모델명 | 파일명 | 대략적 크기 | 비고 |
|---|---|---|---|
| `tiny` | `ggml-tiny.bin` | ~75MB | 초고속 테스트용 |
| `base` | `ggml-base.bin` | ~142MB | 가벼운 일반 용도 |
| `small` | `ggml-small.bin` | ~466MB | 속도/정확도 균형 |
| `medium` | `ggml-medium.bin` | ~1.5GB | 높은 정확도 |
| `large-v1` / `v2` / `v3` | `ggml-large-v*.bin` | ~3.1GB | 최고 정확도 (고용량) |
| `large-v3-turbo` | `ggml-large-v3-turbo.bin` | ~1.6GB | 고속·고정확도 |
| `large-v3-turbo-q5_0` | `ggml-large-v3-turbo-q5_0.bin` | ~574MB | 5-bit 양자화 (추천) |
| `large-v3-turbo-q8_0` | `ggml-large-v3-turbo-q8_0.bin` | ~874MB | 8-bit 양자화 (추천) |
| Silero VAD | `ggml-silero-v6.2.0.bin` | ~2MB | 무음 필터용 (`VAD 받기`) |

---

## 프로젝트 구조

```text
VideoToTexter/
├── VideoToText/                # 핵심 라이브러리 (.NET Standard 2.1)
│   ├── Core/                   # 인터페이스, DTO, TranscriptionOptions
│   ├── Application/            # VideoToTextApp (청크·오버랩·충돌 정책), JobQueueManager
│   └── Infrastructure/         # FFmpegAudioExtractor, WhisperTranscriptionService (VAD 포함), Exporters (SRT/TXT/VTT/JSON)
├── VideoToText.Avalonia/       # 데스크톱 UI 앱 (.NET 8.0 / Avalonia 11.2.3 / CommunityToolkit.Mvvm)
│   ├── Services/               # FfmpegLocator, FFmpegMicrophoneRecorder, ModelStorageService, UserSettingsService
│   ├── ViewModels/             # MainWindowViewModel, JobViewModel
│   └── Views/                  # MainWindow.axaml, MainWindow.axaml.cs
├── VideoToText.Checks/         # 자동 검증 콘솔 스위트 (34개 항목)
├── Doc/                        # ARCHITECTURE.md, FEATURE_SPEC.md, PROJECT_STATUS.md
├── build_macos.sh              # macOS (osx-arm64) 독립 실행 .app / ZIP 빌드 스크립트
├── bundle_ffmpeg.py            # macOS 앱 번들용 FFmpeg 동적 라이브러리 재배치 스크립트
└── build_windows.sh            # Windows (win-x64) 독립 실행 ZIP 크로스 빌드 스크립트
```

---

## 개발 · 검증 · 패키징

### 요구 사항
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download)
- 개발 실행/테스트 시 `ffmpeg`, `ffprobe` (macOS: `brew install ffmpeg`)

### 실행 및 자동 검증
```bash
# 데스크톱 앱 실행
dotnet run --project VideoToText.Avalonia/VideoToText.Avalonia.csproj

# 전체 빌드 및 34개 자동 검증 실행
dotnet build VideoToText.Checks/VideoToText.Checks.csproj
dotnet run --project VideoToText.Checks/VideoToText.Checks.csproj --no-build -- --require-ffmpeg
```

### 독립 실행 패키지 빌드 (macOS 환경 기준)
```bash
# macOS (osx-arm64) .app 및 ZIP 생성
./build_macos.sh

# Windows (win-x64) ZIP 크로스 빌드 (정적 FFmpeg 자동 다운로드 포함)
./build_windows.sh
```

---

## 관련 문서
- [아키텍처 문서](Doc/ARCHITECTURE.md)
- [기능 명세서](Doc/FEATURE_SPEC.md)
- [프로젝트 진행 현황](Doc/PROJECT_STATUS.md)
