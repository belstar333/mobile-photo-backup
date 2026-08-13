# 모바일 사진 백업

Apple 기기의 AFC(Apple File Conduit) 원본 백업과 PTP 보충 백업, Android의 ADB Pull 및 USB MTP 증분 백업, PC 사진·영상의 휴대폰 전송을 지원하는 Windows 데스크톱 앱입니다.

> Windows 탐색기에서 iPhone이 보여도 AFC 연결에는 별도의 **Apple Mobile Device Service**가 필요합니다. 앱은 AFC 검색 결과가 없을 때 Windows 탐색기(PTP) 감지 여부와 Apple 서비스 설치·실행 상태를 함께 진단해 원인별 조치를 표시합니다.

## 제공 기능
- `iPhone·iPad AFC 원본 백업
- `AFC 누락 항목을 확인하는 PTP 보충 백업
- `Android ADB Pull 및 MTP 백업
- `사진·영상·AAE 편집 정보 선택
- `파일 검색, 선택 및 사진 미리보기
- `사진과 영상 자동 폴더 분류
- `파일 크기 및 선택적 SHA-256 검증
- `진행률, 속도, 예상 남은 시간 표시
- `PC 사진·영상을 휴대폰으로 전송
- `Simple/Advanced 화면과 한국어/영어 지원

상세한 기능 및 설명은 **README.md**를 참조하세요.

## 실행 전 준비 

1. Windows 10/11 x64에서 Microsoft Store의 **Apple Devices** 앱 또는 iTunes를 설치해 Apple Mobile Device 드라이버를 준비합니다.
2. iPhone을 USB로 연결하고 잠금을 푼 뒤, iPhone에 표시되는 **이 컴퓨터를 신뢰**를 누릅니다.
3. `iPhonePhotoBackup.exe`를 실행합니다. 관리자 권한은 필요하지 않습니다.

배포 ZIP은 .NET 런타임, AFC 네이티브 라이브러리와 Google Android Platform-Tools의 ADB 실행 파일을 포함한 자체 포함형입니다. 별도 .NET 또는 Platform-Tools 설치는 필요하지 않습니다. Apple 백업에는 Apple 모바일 장치 드라이버가 필요하고 Android MTP는 Windows 기본 미디어 가져오기 기능을 사용합니다.

## 사용 순서

왼쪽의 `설정`에서 사용할 화면 모드를 선택할 수 있습니다. 선택된 모드는 파란색 카드와 체크로 표시되고 즉시 적용되며, 다음 실행에도 유지됩니다.

- `Simple mode`: 복잡한 옵션 없이 기기 연결, 저장 폴더 선택, 기본 증분 백업을 빠르게 시작할 때 사용합니다.
- `Advanced mode`: 파일별 선택, 표시 필터, 저장 구조, 덮어쓰기 정책, SHA-256과 정밀 검사를 직접 설정할 때 사용합니다.

### iPhone은 탐색기에 보이는데 앱에서 보이지 않을 때

Windows 탐색기는 PTP/WPD 경로를 사용하므로 AFC가 준비되지 않아도 iPhone의 `Internal Storage`가 보일 수 있습니다. AFC 원본 백업에는 PC의 **Apple Mobile Device Service**가 별도로 필요합니다.

### Android MTP 백업

Android는 일반적으로 드라이브 문자로 연결되지 않아 Robocopy가 MTP 저장소에 직접 접근할 수 없습니다. 이 앱은 별도 USB 디버깅 없이 Windows의 미디어 가져오기 API로 사진·영상을 복사합니다.

### Android ADB Pull 백업

ADB 방식은 **USB 디버깅 옵션이 반드시 필요합니다.**




