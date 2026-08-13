# 모바일 사진 백업

Apple 기기의 AFC(Apple File Conduit) 원본 백업과 PTP 보충 백업, Android의 ADB Pull 및 USB MTP 증분 백업, PC 사진·영상의 휴대폰 전송을 지원하는 Windows 데스크톱 앱입니다.

> Windows 탐색기에서 iPhone이 보여도 AFC 연결에는 별도의 **Apple Mobile Device Service**가 필요합니다. 앱은 AFC 검색 결과가 없을 때 Windows 탐색기(PTP) 감지 여부와 Apple 서비스 설치·실행 상태를 함께 진단해 원인별 조치를 표시합니다.

## 제공 기능

- 사진, 동영상, Live Photo의 사진·MOV 원본, AAE/XMP 편집 정보 검색
- 기본값이 켜진 `AAE 편집 정보 포함` 옵션으로 AAE를 AFC 백업에 포함하거나 체크 해제로 제외
- 파일 이름·종류 필터와 개별/표시 항목 선택
- 확장자가 알려지지 않은 `기타` 파일도 기본 선택해 DCIM 항목 누락 방지
- 선택한 사진 미리보기(Windows가 디코딩할 수 있는 형식)
- 전체 및 파일별 전송 진행률
- 장치 검색·파일 목록 로딩 중 진행바, 확인 파일 수, 경과 시간, 처리 속도와 예상 남은 시간 표시
- 최초 스캔은 총수량을 알기 전까지 `계산 중`으로 표시하고, 다음 스캔부터 장치별 이전 파일 수·소요 시간을 이용한 예상 퍼센트 제공
- `.partial` 파일과 AFC seek를 이용한 파일 중간 위치 이어받기
- 케이블 분리·장치 오류 시 지수 백오프 자동 재연결(기본 4회)
- JSONL 저널을 이용한 완료 파일 식별 및 비정상 종료 복구
- 완료 전 파일 크기 검증, 선택적인 SHA-256 검증
- 사진·영상을 `Photos`, `Videos`로 분리하거나 원본 `DCIM` 구조를 유지하는 저장 방식 선택
- `Sidecars`, `Other` 분리 및 각 분류 안의 원본 하위 구조 보존으로 같은 파일명 충돌 방지
- 같은 크기의 기존 파일 건너뛰기 또는 덮어쓰기 선택
- 밝은 테마와 모든 입력·목록 컨트롤의 명시적 글자색
- UDID별 최근 백업 폴더와 마지막 백업 시각 기억
- 백업 전 신규·정상·백업본 누락·변경·해시 불일치 분류
- 백업이 필요한 항목만 자동 선택
- 빠른 증분 검사와 저장된 SHA-256을 확인하는 정밀 검사
- 파일 형식별 개수와 촬영/수정 기간 요약
- 실제 장치 수신량 기준 전송 속도와 예상 남은 시간 표시
- AFC 완료 후 Windows 사진 가져오기(PTP) 목록과 대조하는 보충 백업
- 이름·크기·미디어 묶음이 완전히 일치하는 기존 파일은 PTP 전송 전에 제외
- 일부만 일치하는 묶음은 가져온 뒤 SHA-256으로 완전 중복 제거
- PTP 보충본을 `PTP_Extra/Photos`, `Videos`, `Sidecars`, `Other`와 월별 폴더로 분리
- Android USB 파일 전송(MTP) 장치 검색과 기기별 증분 백업
- Android 백업을 `Android_MTP/<기기명_ID>/Photos`, `Videos`, `Sidecars`, `Other`와 월별 폴더로 분리
- Android 기존 백업과 이름·크기·날짜를 대조하고 일부 일치 항목은 전송 후 SHA-256 검증
- Android ADB Pull 방식으로 `DCIM`, `Pictures`, `Movies` 중 원하는 폴더 선택 백업
- ADB 목록 조회 시 파일마다 실행하던 `stat`을 Android toybox의 일괄 실행으로 묶어 대용량 폴더 검색 지연 감소
- Android ADB/MTP 장치 발견 후 사진·영상 목록 자동 로드, 파일별 선택 및 ADB 사진 미리보기
- ADB·MTP의 장치별 마지막 미디어 목록을 PC에 캐시해 다음 실행의 자동 불러오기는 즉시 표시하고, 수동 새로고침·백업 시작 시 원본을 다시 확인
- MTP `카메라/DCIM 폴더만 빠른 검색` 옵션을 기본 제공하며, 해제하면 Pictures·Movies를 포함한 전체 저장소 검색
- ADB 완료 파일은 다음 실행에서 건너뛰고, 전송 중단 파일은 `.partial`로 구분한 뒤 파일 단위로 재시도
- ADB 백업을 `Android_ADB/<기기명_ID>/Photos`, `Videos`, `Sidecars`, `Other`로 분리하면서 원본 폴더 구조 보존
- Google Android SDK Platform-Tools 37.0.1의 `adb.exe`와 필수 DLL 내장, 필요시 외부 `adb.exe`로 변경
- `PC → 휴대폰` 메뉴에서 여러 파일 또는 폴더를 추가하고 Android/iPhone·iPad 전송 대상 선택
- Android는 내장 ADB Push로 `DCIM`, `Pictures`, `Movies` 아래에 직접 전송하고 갤러리 미디어 스캔 요청
- iPhone/iPad는 iCloud Photos 업로드 폴더 또는 Apple Devices USB 사진 동기화용 PC 폴더로 안전하게 전송
- PC 전송도 `.partial` 임시 파일, 완료 크기 검증, 선택적인 SHA-256 검증, 같은 크기 건너뜀·이름 변경 또는 덮어쓰기 지원
- PC 전송 목록에서 개별 선택, 파일별 상태·진행률·결과와 전체 속도·예상 남은 시간 확인 및 중단 지원
- 설정에서 선택하고 다음 실행에도 유지되는 `Simple mode`와 `Advanced mode`
- 샘플 디자인을 반영한 밝은 블루 테마, 커스텀 상단바와 `홈 / Apple 백업 / Android 백업 / PC → 휴대폰 / 백업 기록 / 설정` 좌측 내비게이션
- 선택 모드를 파란 카드와 체크로 표시하고, 자동 불러오기·알림·기본 저장 구조·중복 정책·SHA-256을 실제로 제어하는 설정 화면
- 장치 탐색과 파일 검사 중 퍼센트·진행바·경과/예상 시간이 포함된 전체 로딩 오버레이, 액션 완료 토스트, 앱 디자인과 통일된 확인·완료·오류 모달
- Apple 새로고침에서 장치를 발견하면 자동 선택하고 DCIM 사진·영상 목록을 즉시 불러오는 옵션
- Apple 연결 해제를 주기적으로 확인하고 분리되면 남아 있던 사진·영상 선택 목록과 미리보기 자동 정리
- Android 새로고침에서 ADB/MTP 장치를 발견하면 사진·영상 목록을 즉시 불러오는 옵션
- Simple mode에서는 Apple·Android 기기 카드로 시작하고 Apple, ADB Pull, MTP 핵심 백업 동작만 표시
- Advanced mode 홈에서는 5단계 작업 흐름, 최근 백업, 연결 기기, 저장 위치, 무결성, 파일 목록을 대시보드로 제공
- Advanced mode는 샘플 디자인의 조밀한 대시보드·전송 방식 요약·파일 표·우측 미리보기/상세·고정 진행 영역을 반영
- Advanced Android 화면에서는 `ADB Pull / MTP` 탭을 전환해 필요한 연결 방식만 표시
- 백업 기록 화면에서 완료·건너뜀·실패·용량·시간·평균 속도와 저장 위치, 방식, 검증 결과 확인
- 모드를 바꿔도 선택 기기, 저장 위치, ADB 폴더, 검색어, 파일 선택 및 진행 상태 유지
- Apple 백업 화면에는 AFC로 불러온 Apple 파일만, Android 백업 화면에는 ADB/MTP로 불러온 Android 파일만 표시해 다른 기기의 목록 혼동 방지
- 기본 화면 언어는 영어이며, `Settings → Language`에서 English/한국어를 즉시 전환하고 다음 실행에도 유지
- 영문 모드에서는 연결·검색·캐시·검사·완료 과정에서 실행 중 생성되는 상태 문장과 확인 창까지 영어로 표시

## 실행 전 준비

1. Windows 10/11 x64에서 Microsoft Store의 **Apple Devices** 앱 또는 iTunes를 설치해 Apple Mobile Device 드라이버를 준비합니다.
2. iPhone을 USB로 연결하고 잠금을 푼 뒤, iPhone에 표시되는 **이 컴퓨터를 신뢰**를 누릅니다.
3. `iPhonePhotoBackup.exe`를 실행합니다. 관리자 권한은 필요하지 않습니다.

배포 ZIP은 .NET 런타임, AFC 네이티브 라이브러리와 Google Android Platform-Tools의 ADB 실행 파일을 포함한 자체 포함형입니다. 별도 .NET 또는 Platform-Tools 설치는 필요하지 않습니다. Apple 백업에는 Apple 모바일 장치 드라이버가 필요하고 Android MTP는 Windows 기본 미디어 가져오기 기능을 사용합니다.

### iPhone은 탐색기에 보이는데 앱에서 보이지 않을 때

Windows 탐색기는 PTP/WPD 경로를 사용하므로 AFC가 준비되지 않아도 iPhone의 `Internal Storage`가 보일 수 있습니다. AFC 원본 백업에는 PC의 **Apple Mobile Device Service**가 별도로 필요합니다.

1. iPhone에서는 별도 드라이버를 설치하지 않습니다. 잠금을 풀고 `이 컴퓨터를 신뢰`를 누른 뒤 암호를 입력합니다.
2. PC에서는 Microsoft Store의 **Apple Devices(Apple 기기)** 또는 Apple 공식 Windows용 iTunes 중 하나를 설치합니다.
3. 설치 후 앱을 한 번 실행하고 Windows를 재부팅한 뒤 iPhone을 다시 연결합니다.
4. 계속 감지되지 않으면 `Win + R → services.msc`에서 `Apple Mobile Device Service`가 실행 중이고 시작 유형이 자동인지 확인합니다.
5. 앱은 AFC가 0대일 때 탐색기(PTP) 감지 여부와 Apple 서비스 설치·실행 상태를 비교해 원인별 안내를 표시합니다.

## 사용 순서

왼쪽의 `설정`에서 사용할 화면 모드를 선택할 수 있습니다. 선택된 모드는 파란색 카드와 체크로 표시되고 즉시 적용되며, 다음 실행에도 유지됩니다.

- `Simple mode`: 복잡한 옵션 없이 기기 연결, 저장 폴더 선택, 기본 증분 백업을 빠르게 시작할 때 사용합니다.
- `Advanced mode`: 파일별 선택, 표시 필터, 저장 구조, 덮어쓰기 정책, SHA-256과 정밀 검사를 직접 설정할 때 사용합니다.

1. `새로고침`으로 iPhone을 찾습니다. 설정의 `Apple 장치 발견 후 사진 자동 불러오기`가 켜져 있으면 발견한 장치를 자동 선택하고 DCIM 목록까지 바로 읽습니다.
2. 자동 불러오기를 껐다면 `연결·불러오기`로 DCIM 목록을 읽습니다.
3. 저장 폴더와 저장 구조를 선택하면 빠른 증분 검사가 실행되어 신규·누락·변경·정상 항목을 구분합니다. 새 백업은 사진·영상 분리를 권장하며, 기존 `DCIM` 백업 폴더를 선택하면 원본 구조 유지가 자동 선택됩니다.
4. `AAE 편집 정보 포함`을 켜면 사진 앱의 자르기·회전·필터 기록인 `.AAE`도 함께 백업합니다. 필요 없으면 체크를 해제합니다.
5. `백업 필요 항목만 선택`을 누르거나 검색/종류 필터로 직접 선택합니다. 항목을 클릭하면 오른쪽에서 사진을 미리 볼 수 있습니다.
6. 필요하면 `정밀 검사`를 눌러 이전에 SHA-256을 기록한 백업본의 해시를 다시 확인합니다.
7. 기존 파일 처리 방식과 새 파일 SHA-256 검증 여부를 선택한 뒤 `선택 항목 백업`을 누릅니다.
8. 중단하려면 `일시정지`를 누릅니다. 같은 저장 폴더로 다시 실행하면 완료 파일은 건너뛰고 `.partial` 파일부터 이어받습니다.
9. AFC 백업이 끝난 뒤 `PTP 보충 백업`을 누르면 Windows 사진 가져오기에서만 보이는 항목을 검사합니다. 확인 창의 보충 대상 수량과 용량을 확인하고 전송을 승인합니다.

### Android MTP 백업

1. Android 기기의 잠금을 풀고 USB로 연결합니다.
2. Android의 USB 알림에서 `파일 전송`을 선택합니다.
3. 기본값인 `빠른 검색 · 카메라/DCIM 폴더만`을 사용하면 검색 범위를 줄입니다. Pictures·Movies까지 필요하면 체크를 해제합니다.
4. 앱의 `MTP 새로고침`을 누르면 장치를 자동 선택하고 선택한 범위의 사진·영상 목록을 불러옵니다.
5. 목록에서 백업할 사진과 영상을 선택합니다. MTP는 가져오기 전 원본 미리보기 대신 파일 정보와 선택 기능을 제공합니다.
6. 저장 폴더를 선택한 뒤 `MTP 백업`을 누릅니다.

MTP의 최초 원본 검색은 Windows 사진 가져오기 API와 휴대폰 MTP 구현 속도의 영향을 받습니다. 한 번 완료된 목록은 장치별로 캐시되므로 다음 앱 실행의 자동 불러오기는 빠르며, `MTP 새로고침`과 실제 백업 시작은 새 파일 누락을 막기 위해 장치를 다시 검사합니다.
6. 기존 백업과 대조한 결과 및 이번 복사 수량을 확인하고 전송을 승인합니다.

Android는 일반적으로 드라이브 문자로 연결되지 않아 Robocopy가 MTP 저장소에 직접 접근할 수 없습니다. 이 앱은 별도 USB 디버깅 없이 Windows의 미디어 가져오기 API로 사진·영상을 복사합니다.

### Android ADB Pull 백업

ADB 방식은 **USB 디버깅 옵션이 반드시 필요합니다.**

1. ADB는 프로그램에 포함되어 있으므로 Platform-Tools를 별도로 내려받을 필요가 없습니다.
2. Android의 `설정 → 휴대전화 정보 → 소프트웨어 정보`에서 `빌드 번호`를 여러 번 눌러 개발자 옵션을 활성화합니다. 제조사에 따라 메뉴 이름은 조금 다를 수 있습니다.
3. `설정 → 개발자 옵션 → USB 디버깅`을 켭니다.
4. USB로 PC에 연결하고 휴대폰 잠금을 푼 뒤, `USB 디버깅을 허용하시겠습니까?` RSA 확인 창에서 **허용**을 누릅니다.
5. 앱에서 `ADB 새로고침`을 누르면 장치를 자동 선택하고 `DCIM`, `Pictures`, `Movies`의 사진·영상 목록을 불러옵니다.
6. 목록에서 백업할 파일을 선택합니다. 사진 항목을 클릭하면 내장 ADB로 미리보기를 불러옵니다.
7. 저장 폴더를 선택한 뒤 `ADB Pull 백업`을 누르고 검사 결과를 확인해 전송을 승인합니다.

내장 ADB 대신 Android Studio에 포함된 다른 버전을 사용하려면 `외부 adb.exe로 변경`을 누르면 됩니다.

ADB 백업은 기기별로 `Android_ADB/<기기명_ID>` 아래에 저장됩니다. 같은 경로와 크기의 완료 파일은 다음 실행에서 제외하므로 중단 후 다시 실행할 수 있습니다. 다만 `adb pull`은 AFC처럼 한 파일의 바이트 중간 위치부터 이어받는 기능이 없으므로, 중단 당시 전송 중이던 개별 파일 하나는 처음부터 다시 받습니다.

### PC에서 휴대폰으로 보내기

왼쪽의 `PC → 휴대폰` 메뉴에서 PC의 사진·영상 파일을 휴대폰으로 보낼 수 있습니다.

1. `파일 추가` 또는 `폴더 추가`로 전송 목록을 만듭니다. 폴더 추가는 하위 폴더의 지원 사진·영상·AAE/XMP 파일을 함께 찾습니다.
2. 화면 오른쪽 위에서 `Android · ADB Push` 또는 `iPhone / iPad`를 선택합니다.
3. Android는 USB 디버깅을 켜고 RSA 연결을 허용한 뒤 장치를 새로고침하고, `DCIM / PC Import`, `Pictures / PC Import`, `Movies / PC Import` 중 대상을 선택합니다.
4. iPhone/iPad는 다음 공식 방식 중 하나를 선택합니다.
   - `iCloud Photos 업로드`: iCloud for Windows의 iCloud Photos 폴더를 선택합니다. 복사 후 iCloud 업로드가 완료되면 사진 앱에 나타납니다.
   - `Apple Devices USB 동기화 폴더 준비`: 앱이 준비한 PC 폴더를 Apple Devices 앱의 `사진 → 다음에서 사진 동기화` 대상으로 선택하고 `적용`을 누릅니다.
5. 같은 이름 파일 처리와 SHA-256 검증 여부를 정한 뒤 `휴대폰으로 보내기`를 누릅니다.

Android ADB Push는 파일을 먼저 `.partial` 이름으로 전송해 크기를 검증한 뒤 완성 이름으로 바꾸므로, 연결이 끊긴 미완성 파일이 정상 사진처럼 보이는 것을 줄입니다. iPhone/iPad의 사진 보관함은 Windows에서 AFC DCIM에 임의로 쓰지 않고 Apple이 제공하는 iCloud Photos 또는 Apple Devices 동기화 경로를 사용합니다.

백업 상태 파일은 선택한 저장 폴더의 `.iphone-backup/journal.jsonl`에 기록됩니다. 사진 원본과 함께 보관하되 직접 편집하지 않는 것을 권장합니다.

## 빌드

```powershell
dotnet build IPhoneBackup.sln -c Release
dotnet run --project tests/IPhoneBackup.SelfTest -c Release
dotnet publish src/IPhoneBackup.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o dist/IPhonePhotoBackup-win-x64
```

배포할 때는 `dist/IPhonePhotoBackup-win-x64` 폴더 전체를 압축합니다. EXE만 따로 옮기면 AFC 네이티브 DLL을 찾을 수 없습니다.

## 제한 사항

- iCloud 사진에서 **iPhone 저장 공간 최적화**가 켜져 있고 원본이 기기에 내려와 있지 않으면 AFC의 DCIM에 원본이 없을 수 있습니다. 필요한 원본을 iPhone에 먼저 내려받아야 합니다.
- Windows 탐색기의 `Internal Storage`는 PTP/WPD 가상 보기이므로, 앱이 AFC의 `/DCIM`에서 센 실제 파일 수와 탐색기 속성의 항목 수가 일치하지 않을 수 있습니다. 앱 화면의 `AFC 원본` 유형별 개수와 용량을 백업 기준으로 사용하세요.
- 예를 들어 탐색기 2,758개와 PC 백업 2,279개라면 479개 차이입니다. 앱의 `AFC 원본`도 2,758개이면 빠른 검사에서 남은 항목을 찾아야 하고, `AFC 원본`이 2,279개라면 나머지는 AFC에 노출되지 않는 iCloud/가상 항목일 수 있으므로 기기에 원본을 내려받은 뒤 다시 불러와야 합니다.
- HEIC/HEIF 미리보기는 Windows의 HEIF 이미지 확장 설치 상태에 따라 표시되지 않을 수 있습니다. 백업 전송 자체에는 영향이 없습니다.
- AAE는 사진 픽셀 자체가 아니라 Apple 사진 앱의 비파괴 편집 정보입니다. 같은 이름의 원본과 함께 보관해야 의미가 있으며 일반 Windows 사진 뷰어에서는 사용하지 않을 수 있습니다.
- 정밀 검사의 해시 비교는 과거 백업 시 `새 파일 SHA-256 검증`을 켜서 해시가 저널에 저장된 파일에 적용됩니다. 해시 기록이 없는 기존 파일은 크기로 검사합니다.
- USB/AFC는 보통 단일 스트림이 가장 안정적이므로 이 앱은 파일을 순차 전송합니다. 무리한 다중 스트림보다 재연결·이어받기를 우선합니다.
- PTP는 AFC처럼 파일 내부 바이트 위치부터 이어받기를 보장하지 않습니다. 중단 후 다시 검사하면 이미 완료된 파일은 제외하지만, 전송 중이던 개별 파일은 처음부터 다시 가져올 수 있습니다. 중단된 임시 파일은 `PTP_Extra/Interrupted`에 보존됩니다.
- 배포 ZIP에는 Google Android SDK Platform-Tools 37.0.1의 `adb.exe`, 필수 Windows DLL과 공식 `NOTICE.txt`가 `platform-tools` 폴더에 포함됩니다. 앱은 내장 ADB를 우선 사용하고 사용자가 선택한 외부 ADB, 일반적인 Android SDK 설치 위치와 PATH를 대체 경로로 검사합니다.
- ADB 방식은 USB 디버깅과 최초 RSA 승인이 필요합니다. 디버깅을 켜고 싶지 않다면 기존 Android MTP 백업을 사용하세요.
- ADB는 완료 파일 단위로 이어서 백업합니다. 전송 중이던 `.partial` 파일은 다음 실행에서 해당 파일을 처음부터 다시 받으며, 완료된 다른 파일은 건너뜁니다.
- Android로 보내기는 ADB Push이므로 USB 디버깅과 최초 RSA 승인이 필요합니다. 전송 중단 시 완료된 파일은 같은 크기 검사로 건너뛰지만 전송 중이던 원격 `.partial` 파일은 다음 실행에서 다시 전송합니다.
- iPhone/iPad는 Windows 프로그램이 Photos 보관함에 AFC로 직접 파일을 넣는 방식을 지원하지 않습니다. iCloud Photos 방식은 iCloud 업로드 시간이 추가로 필요하고, Apple Devices 폴더 방식은 복사 완료 후 Apple Devices 앱에서 동기화 적용 단계가 필요합니다. iCloud Photos가 켜져 있으면 Apple Devices의 사진 폴더 동기화 옵션을 사용할 수 없습니다.
- 실기기 연결 검증은 iPhone과 Apple 드라이버가 있는 Windows PC에서 수행해야 합니다.
