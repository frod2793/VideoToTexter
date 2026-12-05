# Video Texter UI·기능·아키텍처 개선 계획

작성일: 2026-12-05 · 기준 커밋: `9b233c1` (`v1.0.0`)

**목표:** 확인된 P0 버그를 수정하고, Avalonia 데스크톱 UI/UX를 개편하며, 다국어·출력 포맷·충돌 정책·성능 옵션·설정 영속화·서비스 분리를 구현하고 자동 검증으로 보증한다.

## Phase 1 (P0): 버그 수정 및 기본 안정성
1. `MainWindowViewModel.StartTranscription()`이 현재 콤보박스 `SelectedModel`이 아닌 대기열 내 `Pending` 작업별 `ModelName`을 검증하도록 수정.
2. 앱 종료 시 녹음 중지 + 활성 다운로드 취소 + `JobQueueManager.StopProcessing()` + `WhisperTranscriptionService.Dispose()` + 설정 저장을 `ShutdownAsync()`로 일괄 처리.
3. `ISubtitleExportService.FileExtension` 도입으로 `VideoToTextApp`의 클래스명 문자열 추론 제거.
4. `SrtSubtitleExporter.FormatTime`의 `time.Hours`를 `(int)time.TotalHours`로 수정하여 24시간 이상 타임스탬프 지원.
5. `VideoToTextApp` 로그의 `"GPU 가속 시도"` 고정 문구를 실제 `useMetalGpu` 플래그와 일치시킴.

## Phase 2 (P1): 인터페이스(UI/UX) 개편
1. **미디어 입력 UX**: 창/대기열 Drag & Drop(파일 및 폴더 일괄 등록), `.webm`/`.flac`/`.ogg`/`.aac` 포맷 확장, 빈 대기열(Empty State) 가이드.
2. **대기열 카드 & 개별 제어**: 모델/언어/출력 요약 배지, 상태 배지, `Running` 작업 즉시 취소, `Failed`/`Cancelled` 재시도, `Completed` Finder 열기, `Pending` 순서 이동(`↑`/`↓`).
3. **전사 결과 미리보기 & 로그 분리**: `TabControl`로 `전사 결과 미리보기`(검색, TXT 복사, SRT 복사)와 `시스템 로그`(자동 스크롤, 선택/전체 복사, 비우기) 분리.
4. **마이크·모델·레이아웃**: `OutputPath` 미지정 시 `~/Documents/VideoTexter/Recordings` 기본 저장, `● REC` 인디케이터, 모델별 대략적 용량 표시·다운로드 취소·로컬 삭제, 타이틀바 안전 여백 및 `GridSplitter` 적용.

## Phase 3 (P1~P2): 핵심 기능 및 성능 확장
1. `WhisperTranscriptionService` 언어(`auto`/`ko`/`en`/`ja`/`zh`), 영어 번역(`WithTranslate()`), 스레드 수(`WithThreads()`) 설정 지원 및 `m_factoryLock` 스레드 안전성 확보.
2. `VttSubtitleExporter`(`.vtt`), `JsonSubtitleExporter`(`.json`) 추가 및 `ExportConflictPolicy` (`FailPreserveExisting`, `AutoRename`, `Overwrite`) 구현.
3. Metal GPU 가속(`GGML_METAL=1/0`) 옵션화.
4. `JobQueueManager`에 `CancelCurrentJob()`, `RetryJob()`, `MoveJob()` 추가.
5. `UserSettingsService`로 `LocalApplicationData/VideoTexter/settings.json` 영속화.

## Phase 4 (P2): 아키텍처 정리 및 검증·문서화
1. `MainWindowViewModel`에서 `FfmpegLocator`, `ModelStorageService`, `UserSettingsService` 분리.
2. `VideoToText.Checks`에 신규 체크(23~30번) 추가 및 `Doc/ARCHITECTURE.md`, `Doc/FEATURE_SPEC.md`, `Doc/PROJECT_STATUS.md` 최신화.
