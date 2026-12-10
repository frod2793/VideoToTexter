# VideoTexter (비디오 텍스터)

> **버전**: `v1.4.2` · **플랫폼**: macOS (Apple Silicon `osx-arm64`) · Windows (`win-x64`)
> OpenAI Whisper (`Whisper.net 1.9.1` / `whisper.cpp 1.8.5`)와 FFmpeg를 내장한 **코지 파스텔 픽셀아트 UI 기반 완전 로컬(오프라인) 영상·음성 텍스트 변환 데스크톱 앱**입니다.

![VideoTexter 메인 화면](Doc/images/main-screen.png)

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
- **코지 파스텔 픽셀아트 UI & 대기열 제어**
  - 한글 픽셀 폰트(`Galmuri11`) 내장, 눈이 편안한 파스텔 다크 팔레트(0px 각진 픽셀 테두리·아케이드 버튼·CRT 웨이브 아이콘)
  - 좌(대기열) / 우(전사 결과 미리보기 · 검색 · TXT/SRT 복사 · 시스템 로그) 분할 레이아웃
  - 실행 중 작업 즉시 취소, 실패/취소 작업 재시도, 대기열 순서 이동(`↑`/`↓`), 완료 파일 열기(Finder / Explorer)
  - 사용자 설정 및 창 크기 자동 저장(`LocalApplicationData/VideoTexter/settings.json`)
- **GitHub Releases 인앱 자동 업데이트**
  - 앱 실행 시 최신 릴리즈 자동 확인 및 상단 `[업데이트 확인]` 버튼 제공
  - 플랫폼별(`osx-arm64` / `win-x64`) ZIP 다운로드 + SHA-256 무결성·ZIP 구조 검증 후 자동 교체 및 재시작

---

## 사용 방법

### 1단계: Whisper 모델 준비
1. 상단 설정 카드의 모델 드롭다운에서 사용할 모델을 선택합니다.
   - 속도와 정확도 균형: **`large-v3-turbo-q5_0` (~574MB)** 또는 **`large-v3-turbo-q8_0` (~874MB)** 추천
2. `[다운로드]` 버튼을 눌러 모델을 내려받습니다. (진행 중 `[취소]`, 다운로드 후 `[삭제]` 가능)
3. 직접 보유한 한국어 파인튜닝 `.bin` 모델이 있다면 `[로컬 추가]` 버튼으로 가져올 수 있습니다.
4. 무음 구간 건너뛰기가 필요하면 `Silero VAD (무음 필터)`를 체크하고 `[VAD 받기 (~2MB)]`로 VAD 모델을 1회 다운로드합니다.

### 2단계: 출력 및 변환 옵션 설정
- **저장 폴더**: `[변경]`으로 출력 폴더를 지정하거나, 비워 두어 원본 파일과 같은 폴더에 저장합니다.
- **언어 / 영어 번역**: `한국어 (ko)`, `자동 감지 (Auto)` 등을 고르고, 필요 시 `영어 번역`을 체크합니다.
- **충돌 정책**: 동일 이름의 결과 파일이 있을 때 `기존 파일 보존 (실패)`, `자동 번호 붙이기 (_1)`, `덮어쓰기` 중 선택합니다.
- **스레드 / Metal GPU**: CPU 스레드 수를 조절하며, macOS에서는 필요 시 `Metal GPU (실험적)`을 켤 수 있습니다.
- **출력 포맷**: `SRT`, `TXT`, `VTT`, `JSON` 중 원하는 포맷을 체크합니다.
> 참고: 각 작업은 **대기열에 등록되는 시점의 모델·언어·포맷·충돌 정책**으로 확정됩니다.

### 3단계: 미디어 파일 추가 또는 마이크 녹음
- **파일 추가**: 상단 `[+ 영상·녹음 파일 추가...]` 버튼을 누르거나, 영상·음성 파일 또는 폴더를 앱 창으로 **드래그 앤 드롭**합니다.
- **마이크 녹음**: 입력 장치를 고른 뒤 `[녹음 시작]`을 누르면 `● REC` 표시와 함께 녹음이 진행됩니다. `[녹음 중지]`를 누르면 `.m4a` 파일이 저장되고 대기열에 자동 등록됩니다.

### 4단계: 대기열 실행 및 제어
- 하단 `[작업 시작/재개]` 버튼을 눌러 순차 변환을 시작합니다.
- 실행 중에는 `[일시정지]`(현재 작업 완료 후 대기) 또는 `[현재 작업 취소]`를 사용할 수 있습니다.
- 대기열 카드에서 `↑`/`↓`로 순서를 바꾸거나, 실패/취소된 항목은 `[재시도]`, 완료된 항목은 `[열기]`(Finder / Explorer에서 결과 파일 선택)로 바로 확인할 수 있습니다.

### 5단계: 전사 결과 미리보기 및 시스템 로그 확인
- **전사 결과 미리보기 탭**: 왼쪽 대기열에서 작업을 선택하면 타임스탬프별 세그먼트가 표시됩니다. 키워드 검색, `[TXT 복사]`, `[SRT 복사]`를 지원합니다.
- **시스템 로그 탭**: 실시간 처리 상태와 세그먼트 로그를 확인하고 `[선택 복사]`, `[전체 복사]`, `[비우기]`를 사용할 수 있습니다.

![VideoTexter 시스템 로그 탭](Doc/images/system-log-tab.png)

---

## 다운로드 및 실행

최신 독립 실행 패키지는 [GitHub Releases](https://github.com/frod2793/VideoToTexter/releases/latest)에서 받을 수 있습니다. (.NET 런타임과 FFmpeg가 포함되어 있어 별도 설치가 필요하지 않습니다.)

### macOS (Apple Silicon `osx-arm64`)
1. `VideoTexter_Standalone_osx-arm64.dmg` (권장 — 열어서 `VideoTexter.app`을 `Applications` 폴더로 드래그) 또는 `VideoTexter_Standalone_osx-arm64.zip` (압축 해제 후 `/Applications`로 이동) 다운로드
2. 실행 시 보안/손상 경고가 표시되면 터미널에서 아래 명령을 실행하세요:
   ```bash
   xattr -cr /Applications/VideoTexter.app
   ```
   > 압축을 푼 폴더에서 바로 실행할 경우 `xattr -cr VideoTexter.app`을 실행하세요.

### Windows (`win-x64`)
1. `VideoTexter_Setup_win-x64.exe` 설치 파일 (권장 — 시작 메뉴·바탕화면 바로가기 및 제거기 포함) 또는 포터블 `VideoTexter_Standalone_win-x64.zip` 다운로드
2. 설치 마법사 완료 후 시작 메뉴의 **VideoTexter**를 실행하거나, 포터블 ZIP 압축 해제 폴더 내 `VideoToText.Avalonia.exe` 실행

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
│   ├── Assets/                 # Galmuri11 한글 픽셀 폰트, 트레이드마크 픽셀아트 앱 아이콘 (AppIcon.icns/.ico/.png)
│   ├── Services/               # FfmpegLocator, FFmpegMicrophoneRecorder, ModelStorageService, UserSettingsService
│   ├── ViewModels/             # MainWindowViewModel, JobViewModel
│   └── Views/                  # MainWindow.axaml, MainWindow.axaml.cs
├── VideoToText.Checks/         # 자동 검증 콘솔 스위트 (40개 항목)
├── .github/workflows/release.yml # macOS(.dmg/.zip) · Windows(Setup.exe/.zip) 자동 빌드·릴리즈
├── installer/windows/VideoTexter.iss # Windows Inno Setup 6 설치 스크립트
├── Doc/                        # ARCHITECTURE.md, FEATURE_SPEC.md, PROJECT_STATUS.md, images/
├── build_macos.sh              # macOS (osx-arm64) 독립 실행 .app / ZIP / DMG 빌드 스크립트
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

# 전체 빌드 및 40개 자동 검증 실행
dotnet build VideoToText.Checks/VideoToText.Checks.csproj
dotnet run --project VideoToText.Checks/VideoToText.Checks.csproj --no-build -- --require-ffmpeg
```

### 독립 실행 패키지 빌드 (macOS 환경 기준)
```bash
# macOS (osx-arm64) .app, ZIP 및 DMG 생성
./build_macos.sh

# Windows (win-x64) ZIP 크로스 빌드 (정적 FFmpeg 자동 다운로드 포함)
./build_windows.sh
```

---

## 관련 문서
- [아키텍처 문서](Doc/ARCHITECTURE.md)
- [기능 명세서](Doc/FEATURE_SPEC.md)
- [프로젝트 진행 현황](Doc/PROJECT_STATUS.md)
