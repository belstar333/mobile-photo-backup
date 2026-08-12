using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IPhoneBackup.App.Services;

public sealed class UiTextLocalizer
{
    private readonly FrameworkElement _root;
    private readonly Dictionary<DependencyObject, Dictionary<DependencyProperty, string>> _koreanValues = [];
    private bool _updating;

    public UiTextLocalizer(FrameworkElement root)
    {
        _root = root;
        _root.LayoutUpdated += (_, _) => ApplyCurrentLanguage();
    }

    public static bool IsEnglish { get; private set; } = true;

    public void SetLanguage(string language)
    {
        IsEnglish = !language.Equals("Korean", StringComparison.OrdinalIgnoreCase);
        ApplyCurrentLanguage();
    }

    public void ApplyCurrentLanguage()
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            if (IsEnglish)
            {
                TranslateTree(_root);
            }
            else
            {
                RestoreKorean();
                CaptureKoreanTree(_root);
            }
        }
        finally
        {
            _updating = false;
        }
    }

    public static string ToCurrent(string text) => IsEnglish ? ToEnglish(text) : text;

    public static string ToEnglish(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !ContainsKorean(text))
        {
            return text;
        }

        if (EnglishTexts.TryGetValue(text, out var exact))
        {
            return exact;
        }

        foreach (var (pattern, replacement) in DynamicPatterns)
        {
            if (Regex.IsMatch(text, pattern))
            {
                return Regex.Replace(text, pattern, replacement);
            }
        }

        var translated = text;
        foreach (var (korean, english) in PhraseReplacements)
        {
            translated = translated.Replace(korean, english, StringComparison.Ordinal);
        }

        translated = Regex.Replace(translated, @"(?<number>\d[\d,]*(?:\.\d+)?)개", "${number} files");
        translated = Regex.Replace(translated, @"(?<number>\d[\d,]*)대", "${number} devices");
        translated = Regex.Replace(translated, @"(?<number>\d+)시간", "${number} hr");
        translated = Regex.Replace(translated, @"(?<number>\d+)분", "${number} min");
        translated = Regex.Replace(translated, @"(?<number>\d+)초", "${number} sec");
        return translated;
    }

    private void TranslateTree(DependencyObject element)
    {
        TranslateProperties(element);
        if (element is DataGrid dataGrid)
        {
            foreach (var column in dataGrid.Columns)
            {
                TranslateProperty(column, DataGridColumn.HeaderProperty);
            }
            return;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(element);
        for (var index = 0; index < childCount; index++)
        {
            TranslateTree(VisualTreeHelper.GetChild(element, index));
        }
    }

    private void CaptureKoreanTree(DependencyObject element)
    {
        CaptureProperties(element);
        if (element is DataGrid dataGrid)
        {
            foreach (var column in dataGrid.Columns)
            {
                CaptureProperty(column, DataGridColumn.HeaderProperty);
            }
            return;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(element);
        for (var index = 0; index < childCount; index++)
        {
            CaptureKoreanTree(VisualTreeHelper.GetChild(element, index));
        }
    }

    private void TranslateProperties(DependencyObject element)
    {
        switch (element)
        {
            case Window window:
                TranslateProperty(window, Window.TitleProperty);
                break;
            case TextBlock textBlock:
                TranslateProperty(textBlock, TextBlock.TextProperty);
                break;
            case HeaderedContentControl headered:
                TranslateProperty(headered, HeaderedContentControl.HeaderProperty);
                TranslateProperty(headered, ContentControl.ContentProperty);
                break;
            case ContentControl contentControl:
                TranslateProperty(contentControl, ContentControl.ContentProperty);
                break;
        }

        if (element is FrameworkElement frameworkElement)
        {
            TranslateProperty(frameworkElement, FrameworkElement.ToolTipProperty);
        }
    }

    private void CaptureProperties(DependencyObject element)
    {
        switch (element)
        {
            case Window window:
                CaptureProperty(window, Window.TitleProperty);
                break;
            case TextBlock textBlock:
                CaptureProperty(textBlock, TextBlock.TextProperty);
                break;
            case HeaderedContentControl headered:
                CaptureProperty(headered, HeaderedContentControl.HeaderProperty);
                CaptureProperty(headered, ContentControl.ContentProperty);
                break;
            case ContentControl contentControl:
                CaptureProperty(contentControl, ContentControl.ContentProperty);
                break;
        }

        if (element is FrameworkElement frameworkElement)
        {
            CaptureProperty(frameworkElement, FrameworkElement.ToolTipProperty);
        }
    }

    private void TranslateProperty(DependencyObject element, DependencyProperty property)
    {
        if (element.GetValue(property) is not string value || !ContainsKorean(value))
        {
            return;
        }

        if (_koreanValues.TryGetValue(element, out var properties)
            && properties.TryGetValue(property, out var koreanValue)
            && ToEnglish(koreanValue).Equals(value, StringComparison.Ordinal))
        {
            return;
        }

        RememberKorean(element, property, value);
        var translated = ToEnglish(value);
        if (!translated.Equals(value, StringComparison.Ordinal))
        {
            element.SetCurrentValue(property, translated);
        }
    }

    private void CaptureProperty(DependencyObject element, DependencyProperty property)
    {
        if (element.GetValue(property) is string value && ContainsKorean(value))
        {
            RememberKorean(element, property, value);
        }
    }

    private void RememberKorean(DependencyObject element, DependencyProperty property, string value)
    {
        if (!_koreanValues.TryGetValue(element, out var properties))
        {
            properties = [];
            _koreanValues[element] = properties;
        }

        if (properties.TryGetValue(property, out var koreanValue)
            && ToEnglish(koreanValue).Equals(value, StringComparison.Ordinal))
        {
            return;
        }

        properties[property] = value;
    }

    private void RestoreKorean()
    {
        foreach (var (element, properties) in _koreanValues)
        {
            foreach (var (property, value) in properties)
            {
                element.SetCurrentValue(property, value);
            }
        }
    }

    private static bool ContainsKorean(string value) => Regex.IsMatch(value, "[가-힣]");

    private static readonly IReadOnlyDictionary<string, string> EnglishTexts = new (string Korean, string English)[]
    {
        ("모바일 사진 백업", "Mobile Photo Backup"),
        ("홈", "Home"),
        ("Apple 백업", "Apple Backup"),
        ("Android 백업", "Android Backup"),
        ("PC → 휴대폰", "PC → Phone"),
        ("백업 기록", "Backup History"),
        ("설정", "Settings"),
        ("도움말", "Help"),
        ("최소화", "Minimize"),
        ("최대화", "Maximize"),
        ("닫기", "Close"),
        ("언어", "Language"),
        ("화면 언어를 선택합니다. 변경 사항은 즉시 적용되고 자동 저장됩니다.", "Choose the display language. Changes apply immediately and are saved automatically."),
        ("화면 모드", "Interface mode"),
        ("선택된 모드는 파란색으로 표시되며 즉시 적용됩니다.", "The selected mode is highlighted in blue and applied immediately."),
        ("연결과 기본 백업에 집중", "Focus on connection and basic backup"),
        ("판정·필터·무결성 세부 제어", "Detailed control of analysis, filters, and integrity"),
        ("자동화", "Automation"),
        ("기본 백업 옵션", "Default backup options"),
        ("기본 설정으로 되돌리기", "Restore defaults"),
        ("설정은 자동 저장됩니다.", "Settings are saved automatically."),
        ("화면과 기본 백업 동작을 내 작업 방식에 맞게 설정합니다. 모든 변경은 자동 저장됩니다.", "Customize the interface and default backup behavior. All changes are saved automatically."),
        ("Apple 장치 발견 후 사진 자동 불러오기", "Automatically load photos after finding an Apple device"),
        ("새로고침에서 장치를 찾으면 자동 선택하고 DCIM 전체 목록을 읽습니다.", "Automatically select a detected device and read its complete DCIM list."),
        ("Android 장치 발견 후 파일 자동 불러오기", "Automatically load files after finding an Android device"),
        ("ADB 또는 MTP 장치를 찾으면 사진과 영상 전체 목록을 바로 읽습니다.", "Read the complete photo and video list after finding an ADB or MTP device."),
        ("MTP 카메라 폴더 빠른 검색", "Fast MTP camera-folder scan"),
        ("DCIM 카메라 롤만 검색해 MTP 대기 시간을 줄입니다. Pictures·Movies는 제외됩니다.", "Scan only the DCIM camera roll to reduce MTP wait time. Pictures and Movies are excluded."),
        ("검사 후 백업 필요 파일 자동 선택", "Automatically select files that need backup"),
        ("신규·누락·변경·해시 불일치 항목만 선택합니다.", "Select only new, missing, changed, or hash-mismatched items."),
        ("작업 알림 표시", "Show action notifications"),
        ("탐색·선택·검사·설정 변경 결과를 화면 오른쪽 아래에 표시합니다.", "Show scan, selection, verification, and settings results at the lower right."),
        ("새 작업에 적용할 기본값입니다. Advanced 화면에서 작업별로 다시 바꿀 수 있습니다.", "These defaults apply to new jobs and can be changed per job in Advanced mode."),
        ("저장 구조", "Folder layout"),
        ("사진·영상 분리 (권장)", "Separate photos and videos (Recommended)"),
        ("원본 DCIM 구조", "Original DCIM structure"),
        ("기존 파일 처리", "Existing file handling"),
        ("같은 크기면 건너뛰기", "Skip files with the same size"),
        ("항상 덮어쓰기", "Always overwrite"),
        ("새 파일 SHA-256 검증", "Verify new files with SHA-256"),
        ("복사 완료 후 해시를 계산해 무결성을 확인합니다.", "Calculate a hash after copying to verify integrity."),
        ("AAE 편집 정보 기본 포함", "Include AAE edit information by default"),
        ("아이폰 사진 앱의 자르기·회전·필터 등 편집 기록을 원본과 함께 보관합니다.", "Keep crop, rotation, filter, and other Photos edits with the original."),
        ("연결 가이드", "Connection guide"),
        ("기기가 보이지 않을 때 아래 순서대로 확인하세요.", "If a device is not visible, check the following."),
        ("Apple 기기", "Apple device"),
        ("잠금을 풀고 ‘이 컴퓨터를 신뢰’를 누르세요. Apple Devices 또는 iTunes 드라이버가 필요합니다.", "Unlock the device and tap ‘Trust This Computer.’ Apple Devices or iTunes drivers are required."),
        ("ADB는 프로그램에 포함되어 있습니다. 개발자 옵션에서 USB 디버깅을 켜고 최초 RSA 허용 창에서 ‘허용’을 누르세요.", "ADB is included. Enable USB debugging and tap Allow in the first RSA prompt."),
        ("휴대폰 USB 설정에서 ‘파일 전송/Android Auto’를 선택하세요. USB 디버깅은 필요하지 않습니다.", "Select ‘File transfer/Android Auto’ in USB settings. USB debugging is not required."),
        ("이어받기 안내", "Resume guide"),
        ("AFC는 .partial 파일의 마지막 바이트부터 이어받습니다. ADB Pull과 MTP는 완료 파일을 건너뛰고 중단 파일만 다시 전송합니다.", "AFC resumes from the last byte of a .partial file. ADB Pull and MTP skip completed files and retry only interrupted files."),
        ("어떤 기기를 백업할까요?", "Which device do you want to back up?"),
        ("기기를 선택하면 연결 방법부터 차례대로 안내합니다.", "Choose a device to see guided connection steps."),
        ("Apple 백업 열기", "Open Apple Backup"),
        ("Android 백업 열기", "Open Android Backup"),
        ("iPhone/iPad · AFC 원본과 PTP 보충", "iPhone/iPad · AFC originals and PTP supplement"),
        ("Android 사진과 동영상 원본", "Android photo and video originals"),
        ("빠른 시작", "Quick start"),
        ("왼쪽에서 Apple 또는 Android 백업을 선택하세요.", "Select Apple or Android Backup on the left."),
        ("기기를 연결하고 사진 목록을 불러오세요.", "Connect a device and load the photo list."),
        ("저장 폴더나 파일을 선택한 뒤 백업을 시작하세요.", "Choose a destination folder and files, then start the backup."),
        ("기기 연결", "Device connection"),
        ("파일 확인 및 선택", "Review and select files"),
        ("저장 설정", "Storage settings"),
        ("백업 시작", "Start backup"),
        ("결과 확인", "Review results"),
        ("최근 백업", "Recent backup"),
        ("기록 없음", "No history"),
        ("연결된 기기", "Connected device"),
        ("연결 대기", "Waiting for connection"),
        ("저장 위치", "Destination"),
        ("선택되지 않음", "Not selected"),
        ("무결성 검사", "Integrity check"),
        ("SHA-256 선택 가능", "Optional SHA-256"),
        ("파일 미리보기", "File preview"),
        ("파일을 선택하면 미리보기가 표시됩니다.", "Select a file to show its preview."),
        ("프로그램의 강점", "Highlights"),
        ("대용량 전송", "Large transfers"),
        ("이어받기", "Resume"),
        ("연결 중단 복구", "Connection recovery"),
        ("SHA-256 검증", "SHA-256 verification"),
        ("USB 직접 전송과 증분 백업", "Direct USB transfer and incremental backup"),
        ("중단 후 완료 지점부터 재개", "Resume after interruption"),
        ("재검색 후 안전하게 계속", "Rescan and continue safely"),
        ("중복 제거와 무결성 확인", "Duplicate removal and integrity checking"),
        ("백업할 파일", "Files to back up"),
        ("파일명", "File name"),
        ("종류", "Type"),
        ("크기", "Size"),
        ("백업 판정", "Backup status"),
        ("상태", "Status"),
        ("빠른 방식", "Quick method"),
        ("안정성 권장", "Recommended for reliability"),
        ("사진·영상 분리 저장 지원", "Separate photo/video folders"),
        ("완료 파일은 다음 실행에서 자동으로 건너뜁니다.", "Completed files are skipped automatically next time."),
        ("새로고침", "Refresh"),
        ("연결·불러오기", "Connect and load"),
        ("사진 불러오기", "Load photos"),
        ("백업 폴더", "Backup folder"),
        ("저장 폴더 선택", "Choose destination folder"),
        ("AAE 편집 정보 포함", "Include AAE edit information"),
        ("해제하면 .AAE 파일을 AFC 전송 대상에서 제외합니다.", "Turn off to exclude .AAE files from AFC transfer."),
        ("ADB 새로고침", "Refresh ADB"),
        ("외부 adb.exe로 변경", "Choose external adb.exe"),
        ("ADB Pull 백업", "ADB Pull backup"),
        ("MTP 새로고침", "Refresh MTP"),
        ("MTP 백업", "MTP backup"),
        ("빠른 검색 · 카메라/DCIM만", "Fast scan · Camera/DCIM only"),
        ("백업 필요 항목만 선택", "Select items that need backup"),
        ("선택 항목 백업", "Back up selected items"),
        ("PTP 보충 백업", "PTP supplemental backup"),
        ("일시정지", "Pause"),
        ("보이는 항목 선택", "Select visible"),
        ("해제", "Clear"),
        ("표시 필터", "Display filters"),
        ("사진", "Photos"),
        ("동영상", "Videos"),
        ("편집 정보", "Edit info"),
        ("기타", "Other"),
        ("파일 이름이나 경로 검색", "Search file name or path"),
        ("사진을 선택하면 여기에 표시됩니다.", "Select a photo to preview it here."),
        ("증분·무결성 검사", "Incremental and integrity analysis"),
        ("빠른 검사", "Quick analysis"),
        ("정밀 검사", "Precise analysis"),
        ("저장 폴더 선택 후 검사 가능", "Choose a destination folder to analyze"),
        ("신규 — · 누락 — · 변경 — · 정상 —", "New — · Missing — · Changed — · Current —"),
        ("원본 DCIM 구조 유지", "Preserve original DCIM structure"),
        ("파일명 또는 경로 검색", "Search file name or path"),
        ("PC에서 휴대폰으로 보내기", "Send from PC to phone"),
        ("PC의 사진과 영상을 선택해 Android로 직접 전송하거나 iPhone/iPad 사진 동기화 폴더로 보냅니다.", "Select PC photos and videos to send directly to Android or to an iPhone/iPad photo-sync folder."),
        ("Android 장치 새로고침", "Refresh Android devices"),
        ("전송 대상", "Transfer target"),
        ("Android ADB 장치", "Android ADB device"),
        ("휴대폰 저장 위치", "Phone destination"),
        ("DCIM / PC Import · 갤러리 사진", "DCIM / PC Import · Gallery photos"),
        ("ADB Push는 USB 디버깅과 휴대폰의 RSA 허용이 필요합니다.", "ADB Push requires USB debugging and RSA authorization on the phone."),
        ("iPhone/iPad 전송 방식", "iPhone/iPad transfer method"),
        ("iCloud Photos 업로드 · 권장", "iCloud Photos upload · Recommended"),
        ("Apple Devices USB 동기화 폴더 준비", "Prepare Apple Devices USB sync folder"),
        ("동기화할 PC 폴더", "PC folder to sync"),
        ("동기화 폴더 선택", "Choose sync folder"),
        ("iCloud for Windows의 iCloud Photos 폴더를 선택하면 복사 후 iPhone 사진 앱으로 동기화됩니다.", "Choose the iCloud Photos folder from iCloud for Windows. Files are synced to the iPhone Photos app after copying."),
        ("전송 옵션", "Transfer options"),
        ("같은 이름의 파일", "Files with the same name"),
        ("같은 크기는 건너뛰고 충돌 시 번호 추가", "Skip same-size files and add a number on conflict"),
        ("전송 후 SHA-256 검증", "Verify with SHA-256 after transfer"),
        ("전송 준비됨", "Ready to transfer"),
        ("파일을 추가하고 전송 대상을 선택하세요.", "Add files and select a transfer target."),
        ("휴대폰으로 보내기", "Send to phone"),
        ("파일 추가", "Add files"),
        ("폴더 추가", "Add folder"),
        ("폴더 여러 개 추가", "Add folders"),
        ("Ctrl 또는 Shift를 눌러 여러 폴더를 한 번에 선택할 수 있습니다.", "Hold Ctrl or Shift to select multiple folders at once."),
        ("파일명, 폴더명 또는 경로 검색", "Search by file name, folder name, or path"),
        ("결과 선택", "Select results"),
        ("결과 해제", "Clear results"),
        ("선택 행 제거", "Remove selected rows"),
        ("목록 비우기", "Clear list"),
        ("전송할 PC 파일을 추가하세요.", "Add PC files to transfer."),
        ("전체 선택", "Select all"),
        ("전체 해제", "Clear all"),
        ("전송", "Transfer"),
        ("PC 경로", "PC path"),
        ("진행", "Progress"),
        ("결과", "Result"),
        ("중단", "Cancel"),
        ("백업 결과 요약", "Backup summary"),
        ("새로 복사", "New copies"),
        ("건너뜀", "Skipped"),
        ("실패", "Failed"),
        ("백업 용량", "Backup size"),
        ("걸린 시간", "Elapsed time"),
        ("평균 속도", "Average speed"),
        ("최근 작업 세부 정보", "Recent operation details"),
        ("항목", "Item"),
        ("내용", "Details"),
        ("마지막 작업", "Last operation"),
        ("아직 완료된 작업이 없습니다.", "No completed operations yet."),
        ("세션 상세 정보", "Session details"),
        ("백업 방식", "Backup method"),
        ("저장 위치 열기", "Open destination"),
        ("준비됨", "Ready"),
        ("Apple 또는 Android 기기를 연결하세요.", "Connect an Apple or Android device."),
        ("작업 준비 중", "Preparing operation"),
        ("계산 중", "Calculating"),
        ("처리 중", "Processing"),
        ("잠시만 기다려 주세요.", "Please wait."),
        ("경과 00:00 · 예상 시간 계산 중", "Elapsed 00:00 · Calculating ETA"),
        ("완료", "Completed"),
        ("작업이 완료되었습니다.", "The operation is complete."),
        ("대기", "Waiting"),
        ("선택되지 않음", "Not selected"),
        ("0개 선택", "0 selected"),
        ("0개", "0"),
        ("파일", "Files"),
        ("선택", "Select"),
        ("촬영/수정 시각", "Captured/modified"),
        ("결과 / 건너뜀 이유", "Result / skip reason")
        ,("▤  이어받기", "▤  Resume")
        ,("◆  SHA-256 검증", "◆  SHA-256 verification")
        ,("● 대기", "● Waiting")
        ,("● 준비", "● Ready")
        ,("↻  연결 중단 복구", "↻  Connection recovery")
        ,("⚡  대용량 전송", "⚡  Large transfers")
        ,("1. 기기 연결", "1. Connect device")
        ,("2. 파일 확인 및 선택", "2. Review and select files")
        ,("3. 저장 설정", "3. Choose destination")
        ,("4. 백업 시작", "4. Start backup")
        ,("5. 결과 확인", "5. Review results")
        ,("ADB Pull  ·  권장", "ADB Pull  ·  Recommended")
        ,("ADB Pull은 USB 디버깅과 최초 RSA 허용이 필요합니다.", "ADB Pull requires USB debugging and initial RSA authorization.")
        ,("ADB Pull을 사용하려면 USB 디버깅을 켜고 최초 RSA 요청을 허용해야 합니다.", "To use ADB Pull, enable USB debugging and approve the initial RSA request.")
        ,("ADB 백업", "ADB Backup")
        ,("ADB 변경", "Change ADB")
        ,("AFC 원본 · PTP 보충", "AFC originals · PTP supplement")
        ,("AFC 원본 백업", "AFC Original Backup")
        ,("AFC에 보이지 않는 항목을 추가 검사하고 완전 중복을 제거", "Check items missing from AFC and remove exact duplicates")
        ,("Android 기기 검색 전", "Android device not scanned")
        ,("Android 기기 백업", "Android Device Backup")
        ,("Apple · Android 지원", "Apple · Android supported")
        ,("Apple AFC 원본 백업", "Apple AFC Original Backup")
        ,("Apple 기기 백업", "Apple Device Backup")
        ,("Apple 또는 Android 기기 선택", "Choose an Apple or Android device")
        ,("Apple 또는 Android 선택", "Choose Apple or Android")
        ,("Apple 선택 백업", "Back Up Selected Apple Files")
        ,("Apple 원본 백업", "Apple Original Backup")
        ,("iPhone/iPad 사진과 동영상 원본", "iPhone/iPad photo and video originals")
        ,("PTP 보충", "PTP Supplement")
        ,("USB 디버깅 없이 Windows MTP로 백업합니다.", "Back up with Windows MTP without USB debugging.")
        ,("USB 디버깅 없이 사용하는 호환 방식", "Compatible method without USB debugging")
        ,("USB 파일 전송 모드로 연결하세요.", "Connect in USB file-transfer mode.")
        ,("권장", "Recommended")
        ,("기기 검색 전", "Device not scanned")
        ,("기기 잠금 해제 후 ‘이 컴퓨터를 신뢰’를 눌러 주세요.", "Unlock the device and tap ‘Trust This Computer.’")
        ,("내장 ADB 대신 다른 adb.exe를 사용", "Use another adb.exe instead of the bundled ADB")
        ,("내장 Android Platform-Tools를 확인하는 중입니다.", "Checking bundled Android Platform-Tools.")
        ,("마지막 백업: 기록 없음", "Last backup: No history")
        ,("백업 기록에서 결과 확인", "Review results in Backup History")
        ,("백업 설정", "Backup settings")
        ,("백업 저장 위치", "Backup destination")
        ,("백업할 기기를 연결하거나 선택하세요.", "Connect or select a device to back up.")
        ,("보충 검사", "Supplemental scan")
        ,("빠른 검사 · 정밀 검사", "Quick analysis · Precise analysis")
        ,("빠른 검색 · 카메라/DCIM 폴더만 (권장)", "Fast scan · Camera/DCIM only (Recommended)")
        ,("빠른 검색은 카메라/DCIM만 읽습니다. Pictures·Movies까지 찾으려면 체크를 해제하세요.", "Fast scan reads only Camera/DCIM. Clear the option to include Pictures and Movies.")
        ,("빠른 파일 단위 증분 백업", "Fast file-level incremental backup")
        ,("새 파일 0개\n변경 파일 0개\n오류 파일 0개", "New files 0\nChanged files 0\nErrors 0")
        ,("새로고침 및 불러오기", "Refresh and load")
        ,("선택할 사진과 영상", "Photos and videos to select")
        ,("아이폰 사진 앱의 자르기·회전·필터 등 편집 정보를 함께 백업합니다.", "Back up crop, rotation, filter, and other iPhone Photos edit information.")
        ,("아이폰 잠금을 풀고 ‘신뢰’를 눌러 주세요.", "Unlock the iPhone and tap ‘Trust.’")
        ,("아직 선택되지 않았습니다. 먼저 저장 폴더를 선택하세요.", "Not selected yet. Choose a destination folder first.")
        ,("연결된 Apple 기기", "Connected Apple device")
        ,("오늘의 요약", "Today’s summary")
        ,("완료·건너뜀·실패", "Completed · Skipped · Failed")
        ,("완료·건너뜀·실패 결과", "Completed, skipped, and failed results")
        ,("원본 DCIM을 직접 읽는 권장 방식 · 중단 지점 이어받기", "Recommended direct DCIM access · Resume after interruption")
        ,("원본 목록 불러오기", "Load source list")
        ,("원본 목록을 불러오세요", "Load the source list")
        ,("장치를 찾으면 설정에 따라 사진과 영상 전체 목록을 자동으로 불러옵니다.", "Automatically load all photos and videos after finding a device, according to Settings.")
        ,("저장 폴더와 옵션", "Destination folder and options")
        ,("저장 폴더와 옵션 선택", "Choose destination and options")
        ,("저장 폴더와 파일을 선택한 뒤 백업을 시작하세요.", "Choose a destination folder and files, then start the backup.")
        ,("진행률·재시도 확인", "Monitor progress and retries")
        ,("진행률과 재시도 상태 확인", "Monitor progress and retry status")
        ,("파일을 선택하면 여기에 표시됩니다.", "Select a file to display it here.")
        ,("폴더 선택", "Choose folder")
        ,("현재 실행에서 완료된 백업 결과가 여기에 표시됩니다.", "Completed backup results from this session appear here.")
        ,("휴대폰 USB 설정에서 ‘파일 전송/Android Auto’를 선택한 뒤 MTP 새로고침을 누르세요.", "Select ‘File transfer/Android Auto’ in USB settings, then refresh MTP.")
        ,("휴대폰 잠금을 풀고 USB 디버깅 허용 창에서 ‘허용’을 눌러 주세요. 완료 파일 단위로 이어서 진행합니다.", "Unlock the phone and tap Allow in the USB debugging prompt. Completed files are resumed automatically.")
        ,("휴대폰에서 USB ‘파일 전송’을 선택하세요.", "Select USB ‘File transfer’ on the phone.")
        ,("연결된 Apple 장치 없음", "No Apple device connected")
        ,("iPhone/iPad 잠금을 풀고 신뢰를 허용한 뒤 다시 새로고침하세요.", "Unlock the iPhone/iPad, trust this computer, and refresh again.")
        ,("Apple 장치를 선택하고 사진을 불러오세요.", "Select an Apple device and load photos.")
        ,("Apple 장치를 찾는 중…", "Searching for Apple devices…")
        ,("Apple 장치 없음", "No Apple device")
        ,("Apple 장치 발견", "Apple device found")
        ,("Apple 장치 연결 해제", "Apple device disconnected")
        ,("Apple 장치 연결이 해제되어 사진과 영상 목록을 비웠습니다.", "The Apple device was disconnected, so the photo and video list was cleared.")
        ,("Apple 장치에서 불러온 사진과 영상만 이 화면에 표시됩니다.", "Only photos and videos loaded from an Apple device are shown here.")
        ,("Apple 파일 0개", "0 Apple files")
        ,("Android 장치에서 불러온 사진과 영상만 이 화면에 표시됩니다.", "Only photos and videos loaded from an Android device are shown here.")
        ,("Android 파일 0개", "0 Android files")
        ,("Android 백업 화면을 열었습니다.", "Opened Android Backup.")
        ,("Apple 백업 화면을 열었습니다.", "Opened Apple Backup.")
        ,("PC 파일을 휴대폰으로 보내는 화면을 열었습니다.", "Opened PC-to-phone transfer.")
        ,("최근 백업 결과를 표시합니다.", "Showing the most recent backup result.")
        ,("변경한 설정은 자동 저장됩니다.", "Changed settings are saved automatically.")
        ,("백업 대시보드를 열었습니다.", "Opened the backup dashboard.")
        ,("화면 이동", "Navigation")
        ,("연결 가이드", "Connection guide")
        ,("설정 화면 오른쪽에서 Apple·ADB·MTP 연결 방법을 확인하세요.", "See Apple, ADB, and MTP connection instructions on the right side of Settings.")
        ,("설정 초기화", "Settings reset")
        ,("권장 기본 설정으로 되돌렸습니다.", "Recommended defaults were restored.")
        ,("기본 백업 옵션 저장", "Default backup options saved")
        ,("새 백업 작업부터 변경한 기본값을 사용합니다.", "The new defaults will be used for future backup jobs.")
        ,("파일 선택", "File selection")
        ,("현재 필터에 보이는 항목을 모두 선택했습니다.", "Selected all items visible in the current filter.")
        ,("선택 해제", "Selection cleared")
        ,("현재 필터에 보이는 항목의 선택을 해제했습니다.", "Cleared all items visible in the current filter.")
        ,("먼저 유효한 백업 저장 폴더를 선택해 주세요.", "Choose a valid backup destination folder first.")
        ,("먼저 연결된 아이폰을 선택해 주세요.", "Select a connected iPhone first.")
        ,("아이폰에 연결하는 중…", "Connecting to iPhone…")
        ,("Apple 기기 연결 중", "Connecting to Apple device")
        ,("잠금을 풀고 ‘이 컴퓨터를 신뢰’를 확인해 주세요.", "Unlock the device and confirm ‘Trust This Computer.’")
        ,("사진 목록을 불러왔습니다.", "Photo list loaded.")
        ,("파일 불러오기 완료", "File loading complete")
        ,("목록 불러오기를 중단했습니다.", "Stopped loading the list.")
        ,("불러오기 중단", "Loading cancelled")
        ,("완료된 항목은 유지됩니다.", "Completed items are retained.")
        ,("기기를 다시 연결하고 파일 목록을 불러오세요.", "Reconnect the device and load the file list.")
        ,("ADB 장치를 찾는 중…", "Searching for ADB devices…")
        ,("ADB 장치 확인", "Checking ADB devices")
        ,("ADB 준비 필요", "ADB setup required")
        ,("ADB 장치 연결됨", "ADB device connected")
        ,("ADB 장치가 연결되지 않아 Android 파일 목록을 비웠습니다.", "No ADB device is connected, so the Android file list was cleared.")
        ,("ADB 장치 연결이 해제되어 파일 목록을 비웠습니다.", "The ADB device was disconnected, so the file list was cleared.")
        ,("ADB 사진과 영상 목록을 불러오는 중…", "Loading ADB photos and videos…")
        ,("ADB 파일 목록을 읽는 중", "Reading ADB file list")
        ,("ADB 목록 불러오기 완료", "ADB list loaded")
        ,("ADB 목록 불러오기 실패", "Failed to load ADB list")
        ,("ADB 목록 불러오기를 중단했습니다.", "Stopped loading the ADB list.")
        ,("ADB 파일을 선택하면 이름과 촬영 정보를 확인할 수 있습니다.", "Select an ADB file to view its name and capture information.")
        ,("MTP 장치를 찾는 중…", "Searching for MTP devices…")
        ,("MTP 장치 연결됨", "MTP device connected")
        ,("MTP 장치 없음", "No MTP device")
        ,("MTP 장치가 연결되지 않아 Android 파일 목록을 비웠습니다.", "No MTP device is connected, so the Android file list was cleared.")
        ,("MTP 사진과 영상 목록을 불러오는 중…", "Loading MTP photos and videos…")
        ,("MTP 목록 불러오기 완료", "MTP list loaded")
        ,("MTP 목록 불러오기 실패", "Failed to load MTP list")
        ,("MTP 목록 불러오기를 중단했습니다.", "Stopped loading the MTP list.")
        ,("MTP 파일을 선택하면 이름과 촬영 정보를 확인할 수 있습니다.", "Select an MTP file to view its name and capture information.")
        ,("PC 파일 추가", "PC files added")
        ,("새로 추가할 수 있는 파일이 없습니다.", "There are no new files to add.")
        ,("Android로 보내기", "Send to Android")
        ,("iPhone/iPad로 보내기", "Send to iPhone/iPad")
        ,("USB 디버깅과 이 컴퓨터의 RSA 허용이 필요합니다.", "USB debugging and RSA authorization for this computer are required.")
        ,("iCloud Photos 또는 Apple Devices의 공식 사진 동기화를 사용합니다.", "Uses official photo syncing through iCloud Photos or Apple Devices.")
        ,("PC 파일 전송 완료", "PC file transfer complete")
        ,("전송 실패", "Transfer failed")
        ,("전송을 중단했습니다.", "Transfer cancelled.")
        ,("현재 파일을 안전하게 중단하는 중…", "Safely stopping the current file…")
        ,("PC 파일 보내기 완료", "PC file transfer complete")
        ,("Android 갤러리가 바로 갱신되지 않으면 갤러리 앱을 다시 열어 주세요.", "If the Android gallery does not update immediately, reopen the Gallery app.")
        ,("iCloud for Windows가 업로드를 마치면 iPhone/iPad 사진 앱에 나타납니다.", "The files appear in Photos on iPhone/iPad after iCloud for Windows finishes uploading.")
        ,("이제 Apple Devices 앱 → 기기 → 사진에서 이 폴더를 선택하고 ‘적용’을 누르세요.", "In Apple Devices, open Device → Photos, select this folder, and click Apply.")
        ,("확인이 필요합니다", "Action required")
        ,("알림", "Notification")
        ,("120MB가 넘는 사진은 USB 대기 시간을 줄이기 위해 미리보기를 생략합니다.", "Preview is skipped for photos larger than 120 MB to reduce USB wait time.")
        ,("AAE 백업 옵션", "AAE backup option")
        ,("AAE 편집 정보 파일을 AFC 백업에 포함합니다.", "AAE edit-information files are included in AFC backup.")
        ,("AAE 편집 정보 파일을 AFC 백업에서 제외합니다.", "AAE edit-information files are excluded from AFC backup.")
        ,("ADB Android 기기를 선택해 주세요. USB 디버깅을 켠 뒤 ADB 새로고침을 누르세요.", "Select an Android ADB device. Enable USB debugging, then refresh ADB.")
        ,("ADB Pull 백업을 중단했습니다. 완료 파일은 다음 실행에서 제외됩니다.", "ADB Pull backup was stopped. Completed files will be excluded next time.")
        ,("ADB Pull 백업을 중단했습니다. 완료된 파일부터 다음 실행에서 이어갑니다.", "ADB Pull backup was stopped. It will resume after completed files next time.")
        ,("ADB Pull 백업을 진행하는 중…", "Running ADB Pull backup…")
        ,("ADB Pull 백업을 취소했습니다.", "ADB Pull backup was cancelled.")
        ,("ADB Pull 진행 중", "ADB Pull in progress")
        ,("ADB Pull을 사용하려면 Android SDK Platform-Tools가 필요합니다.\n\n", "Android SDK Platform-Tools is required to use ADB Pull.\n\n")
        ,("ADB Pull을 선택했습니다. USB 디버깅과 RSA 허용을 확인하세요.", "ADB Pull selected. Check USB debugging and RSA authorization.")
        ,("ADB 기기 없음 · USB 디버깅을 켜고 케이블을 다시 연결하세요.", "No ADB device · Enable USB debugging and reconnect the cable.")
        ,("ADB 기기의 사진과 영상 목록을 자동으로 불러옵니다.", "Automatically loading the ADB device’s photos and videos.")
        ,("ADB 미디어 목록을 검사하는 중…", "Scanning the ADB media list…")
        ,("ADB 빠른 목록", "Fast ADB list")
        ,("ADB 없음 · Android SDK Platform-Tools를 설치하거나 adb.exe 위치를 선택하세요.", "ADB unavailable · Install Android SDK Platform-Tools or choose adb.exe.")
        ,("ADB 작업이 끝난 뒤 다시 선택하면 미리보기를 불러옵니다.", "Select the item again after the ADB operation to load its preview.")
        ,("ADB 증분 검사가 끝났습니다. 추가로 복사할 파일이 없습니다.", "ADB incremental analysis is complete. No additional files need copying.")
        ,("ADB 파일 목록을 불러오지 못했습니다.", "Could not load the ADB file list.")
        ,("adb.exe를 찾지 못했습니다. Android SDK Platform-Tools를 설치하거나 adb.exe 위치를 선택해 주세요.", "adb.exe was not found. Install Android SDK Platform-Tools or choose the adb.exe location.")
        ,("ADB로 검사할 폴더(DCIM, Pictures, Movies)를 하나 이상 선택해 주세요.", "Select at least one ADB folder to scan: DCIM, Pictures, or Movies.")
        ,("ADB로 백업할 사진이나 영상을 하나 이상 선택해 주세요.", "Select at least one photo or video to back up with ADB.")
        ,("ADB로 사진 미리보기를 불러오는 중…", "Loading photo preview with ADB…")
        ,("Advanced mode가 적용되었습니다.", "Advanced mode has been applied.")
        ,("AFC 백업 또는 기존 PTP 보충본과 모두 대응되어 추가 복사가 필요하지 않습니다.", "All items match the AFC backup or existing PTP supplement. No additional copy is needed.")
        ,("AFC 백업에 사용한 저장 폴더를 선택해 주세요.", "Choose the destination folder used for AFC backup.")
        ,("AFC 장치가 없어 Windows 탐색기(PTP) 연결 상태를 확인하는 중입니다.", "No AFC device was found. Checking the Windows Explorer PTP connection.")
        ,("Android ADB Pull 백업", "Android ADB Pull Backup")
        ,("Android ADB Pull 백업 완료", "Android ADB Pull Backup Complete")
        ,("Android ADB Pull 백업을 완료했습니다.\n\n", "Android ADB Pull backup is complete.\n\n")
        ,("Android ADB Pull 증분 백업이 끝났습니다.", "Android ADB Pull incremental backup is complete.")
        ,("Android Debug Bridge (adb.exe)|adb.exe|실행 파일 (*.exe)|*.exe", "Android Debug Bridge (adb.exe)|adb.exe|Executable files (*.exe)|*.exe")
        ,("Android MTP 백업", "Android MTP Backup")
        ,("Android MTP 백업 완료", "Android MTP Backup Complete")
        ,("Android MTP 백업을 완료했습니다.\n\n", "Android MTP backup is complete.\n\n")
        ,("Android MTP 백업을 중단했습니다. 완료된 파일은 다음 검사에서 제외됩니다.", "Android MTP backup was stopped. Completed files will be excluded from the next scan.")
        ,("Android MTP 백업을 진행하는 중…", "Running Android MTP backup…")
        ,("Android MTP 백업을 취소했습니다.", "Android MTP backup was cancelled.")
        ,("Android MTP 사진 목록을 검사하는 중…", "Scanning the Android MTP photo list…")
        ,("Android MTP 장치를 찾는 중…", "Searching for Android MTP devices…")
        ,("Android MTP 장치의 사진과 영상 목록을 자동으로 불러옵니다.", "Automatically loading photos and videos from the Android MTP device.")
        ,("Android MTP 증분 백업이 끝났습니다.", "Android MTP incremental backup is complete.")
        ,("Android SDK Platform-Tools 폴더의 adb.exe를 선택해 주세요.", "Choose adb.exe from the Android SDK Platform-Tools folder.")
        ,("Android SDK Platform-Tools의 adb.exe 선택", "Choose Android SDK Platform-Tools adb.exe")
        ,("Android 사진을 저장할 백업 폴더를 선택해 주세요.", "Choose a backup folder for Android photos.")
        ,("Android 연결 방식", "Android connection method")
        ,("Android 잠금을 풀고 USB 파일 전송 모드를 선택한 뒤 다시 시도하세요.", "Unlock Android, select USB file-transfer mode, and try again.")
        ,("Android 장치를 선택해 주세요. 휴대폰에서 USB 연결을 ‘파일 전송’으로 바꾼 뒤 새로고침하세요.", "Select an Android device. Change USB mode to File transfer on the phone, then refresh.")
        ,("Android 전송 준비 중", "Preparing Android transfer")
        ,("Android 증분 검사가 끝났습니다. 추가로 복사할 항목이 없습니다.", "Android incremental analysis is complete. No additional items need copying.")
        ,("Apple Devices 또는 iTunes의 Apple 모바일 장치 드라이버 설치 상태를 확인해 주세요.", "Check whether the Apple mobile-device driver from Apple Devices or iTunes is installed.")
        ,("Apple Devices에서 동기화할 PC 폴더를 선택해 주세요.", "Choose the PC folder to sync in Apple Devices.")
        ,("Apple Devices에서 동기화할 사진 폴더 선택", "Choose photo folder for Apple Devices sync")
        ,("Apple Mobile Device Service를 다시 시작하고 USB 케이블을 재연결하세요.", "Restart Apple Mobile Device Service and reconnect the USB cable.")
        ,("Apple PTP 보충 백업", "Apple PTP Supplemental Backup")
        ,("Apple 기기 검색 전", "Apple device not scanned")
        ,("Apple 백업 완료", "Apple Backup Complete")
        ,("Apple 백업 완료 · 오류 확인", "Apple Backup Complete · Check Errors")
        ,("Apple 장치 1대 발견", "1 Apple device found")
        ,("Google 공식 Platform-Tools를 설치한 뒤 ‘adb.exe 위치 선택’을 눌러 주세요.", "Install Google’s official Platform-Tools, then choose the adb.exe location.")
        ,("iCloud for Windows를 설치·로그인한 뒤 iCloud Photos 폴더를 선택해 주세요.", "Install and sign in to iCloud for Windows, then choose the iCloud Photos folder.")
        ,("iCloud for Windows의 iCloud Photos 폴더로 복사하면 업로드 후 iPhone/iPad 사진 앱에 동기화됩니다.", "Files copied to the iCloud Photos folder are synced to Photos on iPhone/iPad after upload.")
        ,("iCloud Photos 업로드 폴더 선택", "Choose iCloud Photos upload folder")
        ,("iPhone/iPad 동기화 폴더 준비 중", "Preparing iPhone/iPad sync folder")
        ,("iPhone/iPad 잠금을 풀고 Windows 탐색기에 Internal Storage가 보이는지 확인해 주세요.", "Unlock the iPhone/iPad and confirm that Internal Storage appears in Windows Explorer.")
        ,("iPhone/iPad가 분리되었습니다. 다시 연결한 뒤 새로고침하세요.", "The iPhone/iPad was disconnected. Reconnect it and refresh.")
        ,("Microsoft Store의 Apple Devices 또는 Apple 공식 iTunes를 설치하고 Windows를 다시 시작하세요.", "Install Apple Devices from Microsoft Store or Apple’s official iTunes, then restart Windows.")
        ,("MTP 검색 범위", "MTP scan scope")
        ,("MTP 검색 범위가 변경되어 기존 목록을 비웠습니다. MTP 새로고침을 눌러 주세요.", "The MTP scan scope changed, so the existing list was cleared. Refresh MTP.")
        ,("MTP 빠른 목록", "Fast MTP list")
        ,("MTP 파일 목록을 불러오지 못했습니다.", "Could not load the MTP file list.")
        ,("MTP로 백업할 사진이나 영상을 하나 이상 선택해 주세요.", "Select at least one photo or video to back up with MTP.")
        ,("MTP를 선택했습니다. 휴대폰 USB 설정에서 파일 전송을 선택하세요.", "MTP selected. Choose File transfer in the phone’s USB settings.")
        ,("MTP에서는 파일 정보와 선택 기능을 제공합니다. 사진 미리보기는 백업 후 확인할 수 있습니다.", "MTP provides file information and selection. Photo previews are available after backup.")
        ,("Pictures·Movies를 포함한 전체 저장소를 검색합니다.", "Scanning the full storage, including Pictures and Movies.")
        ,("Platform-Tools의 adb.exe 위치를 선택해 주세요.", "Choose the Platform-Tools adb.exe location.")
        ,("PTP 보충 검사가 끝났습니다. 추가로 복사할 항목이 없습니다.", "PTP supplemental analysis is complete. No additional items need copying.")
        ,("PTP 보충 백업 대상을 검사하는 중…", "Scanning PTP supplemental backup targets…")
        ,("PTP 보충 백업 완료", "PTP Supplemental Backup Complete")
        ,("PTP 보충 백업을 완료했습니다.\n\n", "PTP supplemental backup is complete.\n\n")
        ,("PTP 보충 백업을 중단했습니다. 완료된 파일은 다음 검사에서 제외됩니다.", "PTP supplemental backup was stopped. Completed files will be excluded from the next scan.")
        ,("PTP 보충 백업을 취소했습니다.", "PTP supplemental backup was cancelled.")
        ,("PTP 보충 백업이 끝났습니다.", "PTP supplemental backup is complete.")
        ,("PTP 보충 파일을 가져오는 중…", "Importing PTP supplemental files…")
        ,("services.msc에서 해당 서비스를 시작한 뒤 다시 새로고침하세요.", "Start the service in services.msc, then refresh again.")
        ,("SHA-256 검사 사용", "Use SHA-256 verification")
        ,("SHA-256 완전 중복 검사", "SHA-256 exact-duplicate check")
        ,("Simple mode가 적용되었습니다.", "Simple mode has been applied.")
        ,("USB 디버깅, 휴대폰의 RSA 허용 상태, 케이블 연결을 확인해 주세요.", "Check USB debugging, RSA authorization on the phone, and the cable connection.")
        ,("USB 디버깅과 휴대폰의 RSA 허용 상태를 확인하세요.", "Check USB debugging and RSA authorization on the phone.")
        ,("USB 디버깅과 휴대폰의 RSA 허용 상태를 확인해 주세요.", "Check USB debugging and RSA authorization on the phone.")
        ,("USB 디버깅을 켜고 Android 기기에서 이 컴퓨터의 RSA 연결을 허용한 뒤 새로고침해 주세요.", "Enable USB debugging, authorize this computer’s RSA connection on Android, then refresh.")
        ,("USB 디버깅이 켜져 있는지, 휴대폰에서 이 PC의 RSA 키를 허용했는지 확인해 주세요.", "Check that USB debugging is enabled and this PC’s RSA key is authorized on the phone.")
        ,("Windows에서 이 이미지 코덱을 열 수 없습니다. HEIF 이미지 확장 설치 여부를 확인해 주세요.", "Windows cannot open this image codec. Check whether HEIF Image Extensions is installed.")
        ,("검사", "Analysis")
        ,("검사 중", "Analyzing")
        ,("검사를 중단했습니다.", "Analysis was cancelled.")
        ,("검사할 백업 저장 폴더를 선택해 주세요.", "Choose a backup destination folder to analyze.")
        ,("기기 감지됨 · 휴대폰의 ‘USB 디버깅을 허용하시겠습니까?’에서 허용을 누르세요.", "Device detected · Tap Allow in the phone’s USB debugging prompt.")
        ,("기기를 연결하면 사진과 영상 목록이 표시됩니다.", "Connect a device to display its photos and videos.")
        ,("기존 Android 백업과 모두 대응됩니다.", "All items match the existing Android backup.")
        ,("날짜 정보 없음", "No date information")
        ,("남아 있던 사진과 영상 목록을 정리했습니다.", "The remaining photo and video list was cleared.")
        ,("내장 ADB", "Bundled ADB")
        ,("내장 ADB를 찾지 못했습니다. 설정에서 adb.exe 위치를 확인해 주세요.", "Bundled ADB was not found. Check the adb.exe location in Settings.")
        ,("동영상은 백업 후 기본 플레이어에서 확인할 수 있습니다.", "Videos can be viewed in the default player after backup.")
        ,("먼저 iPhone/iPad를 연결하고 AFC 사진 목록을 불러오세요.", "Connect an iPhone/iPad and load the AFC photo list first.")
        ,("먼저 아이폰에 연결하고 사진 목록을 불러오세요.", "Connect to the iPhone and load the photo list first.")
        ,("모바일 사진을 저장할 백업 폴더를 선택하세요", "Choose a backup folder for mobile photos")
        ,("방금 갱신", "Updated just now")
        ,("백업 대상 선택", "Select backup targets")
        ,("백업 완료", "Backup Complete")
        ,("백업 완료 · 일부 오류", "Backup Complete · Some Errors")
        ,("백업 작업이 끝났습니다.", "The backup operation is complete.")
        ,("백업 저장 폴더를 선택해 주세요.", "Choose a backup destination folder.")
        ,("백업 준비 중…", "Preparing backup…")
        ,("백업이 일시정지되었습니다.", "Backup has been paused.")
        ,("백업할 파일을 하나 이상 선택해 주세요.", "Select at least one file to back up.")
        ,("변경한 자동화 및 검증 옵션을 저장했습니다.", "Automation and verification options were saved.")
        ,("빠른 증분 검사 준비 중…", "Preparing quick incremental analysis…")
        ,("빠른 증분 검사가 끝났습니다.", "Quick incremental analysis is complete.")
        ,("사진·영상|*.jpg;*.jpeg;*.png;*.heic;*.heif;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.dng;*.mp4;*.mov;*.m4v;*.avi;*.mkv;*.wmv;*.3gp;*.webm;*.aae;*.xmp|모든 파일|*.*", "Photos and videos|*.jpg;*.jpeg;*.png;*.heic;*.heif;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.dng;*.mp4;*.mov;*.m4v;*.avi;*.mkv;*.wmv;*.3gp;*.webm;*.aae;*.xmp|All files|*.*")
        ,("사진과 영상을 검사하는 중", "Scanning photos and videos")
        ,("사진과 영상을 불러오는 중", "Loading photos and videos")
        ,("새 파일은 ADB 새로고침 또는 백업 시작 시 다시 확인합니다.", "New files are checked again when refreshing ADB or starting backup.")
        ,("새 파일은 MTP 새로고침 또는 백업 시작 시 다시 확인합니다.", "New files are checked again when refreshing MTP or starting backup.")
        ,("설정 저장", "Settings saved")
        ,("신규·누락·변경 항목만 선택했습니다.", "Selected only new, missing, and changed items.")
        ,("아이폰", "iPhone")
        ,("아이폰에서 미리보기를 불러오는 중…", "Loading preview from iPhone…")
        ,("아이폰이 연결되지 않았습니다.", "iPhone is not connected.")
        ,("언어 변경", "Language changed")
        ,("연결된 Android MTP 장치 없음 · 휴대폰에서 USB ‘파일 전송’을 선택하세요.", "No connected Android MTP device · Select USB File transfer on the phone.")
        ,("예상 시간 계산 중", "Calculating ETA")
        ,("오류 포함", "Contains errors")
        ,("완료 처리 중", "Finalizing")
        ,("완료 파일은 다음 실행에서 건너뜁니다. 중단 시 전송 중이던 한 파일만 처음부터 다시 받습니다. 계속할까요?", "Completed files are skipped next time. If interrupted, only the file in progress restarts from the beginning. Continue?")
        ,("외부 ADB", "External ADB")
        ,("원본 항목 확인 중", "Checking source items")
        ,("이 파일 형식은 이미지 미리보기를 지원하지 않습니다.", "This file format does not support image preview.")
        ,("일부 일치 항목은 전송 후 SHA-256으로 완전 중복을 제거합니다. 계속할까요?", "Partially matching items are transferred and exact duplicates are removed with SHA-256. Continue?")
        ,("일부만 일치하는 묶음은 안전을 위해 가져온 뒤 SHA-256으로 실제 중복을 제거합니다. 계속할까요?", "Partially matching groups are imported and exact duplicates are removed with SHA-256. Continue?")
        ,("일시정지 요청", "Pause requested")
        ,("작업이 끝난 뒤 다시 선택하면 미리보기를 불러옵니다.", "Select the item again after the operation to load its preview.")
        ,("장치 연결 대기", "Waiting for device connection")
        ,("장치를 선택하면 사진과 영상 목록을 불러옵니다.", "Select a device to load its photos and videos.")
        ,("장치를 확인하는 중", "Checking device")
        ,("저장 위치 선택", "Destination selected")
        ,("저장 위치 선택 완료", "Destination selection complete")
        ,("전송 중단됨", "Transfer cancelled")
        ,("정밀 검사 완료", "Precise analysis complete")
        ,("정밀 무결성 검사 준비 중…", "Preparing precise integrity analysis…")
        ,("정밀 무결성 검사가 끝났습니다.", "Precise integrity analysis is complete.")
        ,("증분 검사 완료", "Incremental analysis complete")
        ,("카메라/DCIM 폴더만 빠르게 검색합니다.", "Quickly scanning only the Camera/DCIM folder.")
        ,("크기 + SHA-256 검증", "Size + SHA-256 verification")
        ,("크기 기반 증분 검사", "Size-based incremental analysis")
        ,("탐색기 연결만 감지됨", "Explorer-only connection detected")
        ,("탐색기(PTP) 감지 · AFC 드라이버 확인 필요", "Explorer PTP detected · Check AFC driver")
        ,("탐색기에서는 감지됨 · AFC 연결 준비 필요", "Detected in Explorer · AFC setup required")
        ,("파일 목록을 먼저 불러오세요", "Load the file list first")
        ,("파일 준비 후 Apple Devices 앱의 사진에서 ‘다음에서 사진 동기화’를 켜고 이 폴더를 선택한 뒤 적용하세요.", "After preparing the files, enable Sync Photos From in Apple Devices, choose this folder, and apply.")
        ,("파일 크기 검사", "File-size check")
        ,("파일 크기 검증", "File-size verification")
        ,("파일을 가져오는 중", "Importing files")
        ,("파일을 검사하는 중", "Scanning files")
        ,("필수 AFC 라이브러리를 찾지 못했습니다. 압축을 푼 폴더 구조를 그대로 유지해 주세요.", "Required AFC libraries were not found. Keep the extracted folder structure unchanged.")
        ,("한국어가 화면 언어로 적용되었습니다.", "Korean is now the display language.")
        ,("현재 청크를 저장하고 일시정지하는 중…", "Saving the current chunk and pausing…")
        ,("현재 파일 상태를 안전하게 저장한 뒤 중단합니다.", "Safely saving the current file state before stopping.")
        ,("화면 모드 변경", "Interface mode changed")
        ,("휴대폰 USB 설정에서 ‘파일 전송’을 선택하세요.", "Select File transfer in the phone’s USB settings.")
        ,("휴대폰 잠금을 풀고 ‘USB 디버깅을 허용하시겠습니까?’ 창에서 이 PC의 RSA 키를 허용해 주세요.", "Unlock the phone and authorize this PC’s RSA key in the USB debugging prompt.")
        ,("휴대폰 잠금을 풀고 USB 디버깅 RSA 허용 창을 확인하세요.", "Unlock the phone and check the USB debugging RSA prompt.")
        ,("휴대폰 잠금을 풀고 USB 설정에서 ‘파일 전송/Android Auto’를 선택해 주세요.", "Unlock the phone and select File transfer/Android Auto in USB settings.")
        ,("휴대폰 잠금을 풀고 USB 알림에서 ‘파일 전송’을 선택했는지 확인해 주세요.", "Unlock the phone and confirm that File transfer is selected in the USB notification.")
        ,("휴대폰으로 보낼 PC 파일을 하나 이상 선택해 주세요.", "Select at least one PC file to send to the phone.")
        ,("휴대폰으로 보낼 사진과 영상 선택", "Select photos and videos to send to the phone")
        ,("휴대폰으로 보낼 사진과 영상이 있는 폴더 선택", "Choose a folder containing photos and videos to send")
        ,("휴대폰으로 보낼 폴더 선택 (여러 개 선택 가능)", "Choose folders to send to the phone (multiple selection supported)")
        ,("선택된 기기:", "Selected device:")
        ,("없음", "None")
        ,("연결 안 됨", "Not connected")
        ,("연결 준비 필요", "Connection setup required")
        ,("연결됨", "Connected")
        ,("승인 대기", "Authorization pending")
        ,("기기를 선택하면 연결부터 백업까지 차례대로 안내합니다.", "Select a device and we’ll guide you through connection and backup, step by step.")
        ,("iPhone/iPad 사진 및 동영상 백업", "Back up iPhone/iPad photos and videos")
        ,("Android 사진 및 동영상 백업", "Back up Android photos and videos")
        ,("연결 시작", "Connect")
        ,("파일 단위 이어받기", "File-level resume")
        ,("소스 폴더", "Source folders")
        ,("DCIM 전체", "Entire DCIM")
        ,("사진 · 동영상 · 편집 정보", "Photos · Videos · Edit info")
        ,("보호 기능", "Protection")
        ,("빠른 중복 검사", "Fast duplicate check")
        ,("SHA-256 선택 검증", "Optional SHA-256 verification")
        ,("빠른 중복 검사 + SHA-256", "Fast duplicate check + SHA-256")
        ,("전체", "All")
        ,("전체 목록", "Full list")
        ,("파일 정보", "File information")
        ,("종류 · 크기 · 촬영 시각", "Type · Size · Captured")
        ,("원본 경로", "Source path")
        ,("완료 파일은 자동으로 건너뛰고 중단 파일은 안전하게 이어갑니다.", "Completed files are skipped automatically, and interrupted files resume safely.")
        ,("사진·영상 분리 저장", "Separate photo/video folders")
        ,("0개 선택 · 0B", "0 selected · 0 B")
        ,("① 개발자 옵션과 USB 디버깅 켜기\n② USB 연결 후 휴대폰 잠금 해제\n③ RSA 허용 창에서 ‘허용’ 선택\n④ 새로고침하여 파일 목록 불러오기", "① Enable Developer options and USB debugging\n② Connect via USB and unlock the phone\n③ Select Allow in the RSA authorization prompt\n④ Refresh to load the file list")
        ,("ADB Pull 사용 순서", "ADB Pull steps")
        ,("ADB 연결 상태", "ADB connection status")
        ,("adb.exe 선택", "Choose adb.exe")
        ,("AFC 원본 백업을 우선 사용하며, 노출되지 않는 항목은 PTP로 보충 검사합니다.", "Use AFC original backup first, then scan with PTP for items not exposed through AFC.")
        ,("AFC에 보이지 않는 사진을 추가 스캔하고 완전 중복을 제외합니다.", "Scan for additional photos not visible through AFC and exclude exact duplicates.")
        ,("Android 기기", "Android device")
        ,("Apple · AFC 원본 / PTP 보충", "Apple · AFC originals / PTP supplemental")
        ,("Apple · Android 연결 지원", "Apple · Android connection support")
        ,("Apple 파일 시스템의 원본 폴더 구조 유지 · 대용량 안정성 · 파일 단위 이어받기", "Preserve original Apple file-system folders · Reliable large transfers · File-level resume")
        ,("DCIM  ·  카메라 사진과 동영상", "DCIM · Camera photos and videos")
        ,("Movies  ·  동영상 파일", "Movies · Video files")
        ,("MTP · 일반 사용자 접근", "MTP · Standard user access")
        ,("MTP 연결 상태", "MTP connection status")
        ,("Pictures  ·  스크린샷과 이미지", "Pictures · Screenshots and images")
        ,("USB 디버깅 없이 Windows MTP로 사진과 영상을 불러옵니다.", "Load photos and videos through Windows MTP without USB debugging.")
        ,("USB 직접 전송", "Direct USB transfer")
        ,("같은 크기면 건너뜀", "Skip files with the same size")
        ,("개발자 옵션에서 USB 디버깅을 켠 뒤, 휴대폰의 ‘USB 디버깅을 허용하시겠습니까?’ 창에서 허용을 누르세요.", "Enable USB debugging in Developer options, then tap Allow in the phone’s USB debugging prompt.")
        ,("검색할 폴더", "Folders to scan")
        ,("권장 · 기본", "Recommended · Default")
        ,("기기 감지  →  RSA 승인  →  파일 목록", "Device detected → RSA authorization → File list")
        ,("기기 및 파일 상세", "Device and file details")
        ,("기기 새로고침", "Refresh devices")
        ,("기기 연결 및 폴더", "Connection and folders")
        ,("기존 파일", "Existing files")
        ,("미리보기를 지원하지 않는 형식은 아래 파일 정보로 확인하세요.", "For formats without previews, check the file information below.")
        ,("백업 기록에서 결과를 확인하세요.", "Review the results in Backup History.")
        ,("백업 옵션", "Backup options")
        ,("백업 항목 상태", "Backup item status")
        ,("백업할 폴더", "Folders to back up")
        ,("변경", "Changed")
        ,("변경 파일만 처리", "Process changed files only")
        ,("빠른 검색 · 카메라/DCIM만 (권장)", "Quick scan · Camera/DCIM only (Recommended)")
        ,("사진·영상 분리", "Separate photos/videos")
        ,("사진·영상 분리 또는 DCIM 유지", "Separate photos/videos or preserve DCIM")
        ,("선택 기기", "Selected device")
        ,("선택 수량 · 용량", "Selected count · Size")
        ,("선택 행의 백업 판정과 전송 상태는 파일 목록에서 바로 확인할 수 있습니다.", "Check the selected row’s backup assessment and transfer status directly in the file list.")
        ,("선택한 파일의 표 항목에서 확인", "See the selected file’s row in the table")
        ,("신뢰 필요", "Trust required")
        ,("연결 및 사진 불러오기", "Connect and load photos")
        ,("연결 상태 실시간 확인", "Real-time connection status")
        ,("연결 상태 흐름", "Connection status flow")
        ,("완료 · 건너뜀 · 실패 결과", "Completed · Skipped · Failed results")
        ,("완료된 파일 단위로 이어서 진행", "Resume at completed-file boundaries")
        ,("원본 DCIM 유지", "Preserve original DCIM")
        ,("원본 파일 수량", "Source file count")
        ,("자동 감지", "Auto detect")
        ,("저장 위치 선택 전", "No destination selected")
        ,("저장 폴더", "Destination folder")
        ,("저장 폴더 및 정책", "Destination folder and policy")
        ,("저장 폴더 설정에서 변경", "Change in destination settings")
        ,("전송 상태", "Transfer status")
        ,("종류 · 크기", "Type · Size")
        ,("종류 · 크기 · 촬영/수정", "Type · Size · Captured/modified")
        ,("중단 지점부터 재개", "Resume from interruption")
        ,("중복 제거와 데이터 검증", "Deduplication and data verification")
        ,("증분 · 무결성 검사", "Incremental · Integrity analysis")
        ,("증분 백업", "Incremental backup")
        ,("증분 백업 상태 자동 반영", "Automatically update incremental backup status")
        ,("진행률", "Progress")
        ,("체크를 해제하면 Pictures와 Movies까지 검색합니다.", "Clear this option to include Pictures and Movies in the scan.")
        ,("촬영 / 수정", "Captured / Modified")
        ,("파일 단위 이어받기 사용", "Use file-level resume")
        ,("파일 목록", "File list")
        ,("파일 무결성 확인", "File integrity check")
        ,("파일을 선택하면 미리보기와 상세 정보가 표시됩니다.", "Select a file to see its preview and details.")
        ,("폴더 구조", "Folder layout")
        ,("필요 항목 선택", "Select required items")
        ,("현재 모드", "Current mode")
        ,("휴대폰 USB 연결 방식을 ‘파일 전송(MTP)’으로 선택한 뒤 새로고침하세요. ADB보다 파일 탐색 범위가 제한될 수 있습니다.", "Set the phone’s USB mode to File transfer (MTP), then refresh. File access may be more limited than with ADB.")
    }
    .GroupBy(pair => pair.Korean, StringComparer.Ordinal)
    .ToDictionary(group => group.Key, group => group.Last().English, StringComparer.Ordinal);

    private static readonly (string Korean, string English)[] PhraseReplacements =
    [
        ("사진과 영상", "photos and videos"),
        ("사진과 동영상", "photos and videos"),
        ("사진·영상", "photos/videos"),
        ("파일 목록", "file list"),
        ("백업 저장 폴더", "backup destination folder"),
        ("저장 폴더", "destination folder"),
        ("백업 필요", "backup required"),
        ("연결이 해제되어", "was disconnected, so"),
        ("자동으로 불러옵니다", "is loaded automatically"),
        ("불러오는 중", "loading"),
        ("불러왔습니다", "loaded"),
        ("찾는 중", "searching"),
        ("검사하는 중", "analyzing"),
        ("전송 중", "transferring"),
        ("백업 중", "backing up"),
        ("건너뜀", "Skipped"),
        ("완료", "Completed"),
        ("실패", "Failed"),
        ("중단", "Cancelled"),
        ("새로고침", "Refresh"),
        ("장치", "device"),
        ("기기", "device"),
        ("파일", "file"),
        ("사진", "photo"),
        ("영상", "video"),
        ("원본", "source"),
        ("선택", "selected"),
        ("연결", "connection"),
        ("준비", "ready"),
        ("대기", "waiting"),
        ("경과", "elapsed"),
        ("남은 약", "about"),
        ("확인", "checked"),
        ("없음", "none"),
        ("오류", "error"),
        ("변경", "changed"),
        ("새 파일", "new files"),
        ("저장", "saved")
    ];

    private static readonly (string Pattern, string Replacement)[] DynamicPatterns =
    [
        (@"^내장 ADB 연결 (?<connected>[\d,]+)대 · 허용 대기 (?<pending>[\d,]+)대$", "Bundled ADB · ${connected} connected · ${pending} awaiting authorization"),
        (@"^외부 ADB 연결 (?<connected>[\d,]+)대 · 허용 대기 (?<pending>[\d,]+)대$", "External ADB · ${connected} connected · ${pending} awaiting authorization"),
        (@"^내장 ADB 연결 (?<connected>[\d,]+)대$", "Bundled ADB · ${connected} connected"),
        (@"^외부 ADB 연결 (?<connected>[\d,]+)대$", "External ADB · ${connected} connected"),
        (@"^ADB 장치 검색 실패: (?<message>[\s\S]+?)\r?\n\r?\nUSB 디버깅이 켜져 있는지, 휴대폰에서 이 PC의 RSA 키를 허용했는지 확인해 주세요\.$", "ADB device search failed: ${message}\n\nCheck that USB debugging is enabled and that this PC’s RSA key is authorized on the phone."),
        (@"^Android MTP 장치 검색 실패: (?<message>[\s\S]+)$", "Android MTP device search failed: ${message}"),
        (@"^Apple 장치 검색 실패: (?<message>[\s\S]+?)\r?\n\r?\nApple Devices 또는 iTunes의 Apple 모바일 장치 드라이버 설치 상태를 확인해 주세요\.$", "Apple device search failed: ${message}\n\nCheck that the Apple mobile device driver from Apple Devices or iTunes is installed."),
        (@"^ADB 사진·영상 목록을 읽지 못했습니다: (?<message>[\s\S]+?)\r?\n\r?\nUSB 디버깅과 휴대폰의 RSA 허용 상태를 확인해 주세요\.$", "Could not read the ADB photo and video list: ${message}\n\nCheck USB debugging and RSA authorization on the phone."),
        (@"^MTP 사진·영상 목록을 읽지 못했습니다: (?<message>[\s\S]+?)\r?\n\r?\n휴대폰 잠금을 풀고 USB 설정에서 ‘파일 전송/Android Auto’를 선택해 주세요\.$", "Could not read the MTP photo and video list: ${message}\n\nUnlock the phone and select File transfer/Android Auto in USB settings."),
        (@"^사진 목록을 읽지 못했습니다: (?<message>[\s\S]+?)\r?\n\r?\n아이폰 잠금을 풀고 이 컴퓨터를 신뢰했는지 확인해 주세요\.$", "Could not read the photo list: ${message}\n\nUnlock the iPhone and confirm that it trusts this computer."),
        (@"^(?<name>.+)은\(는\) Windows 탐색기에서 감지되지만 AFC용 Apple Mobile Device Service가 없습니다\. Microsoft Store의 Apple Devices 또는 Apple 공식 iTunes를 설치하고 Windows를 다시 시작하세요\.$", "${name} is detected in Windows Explorer, but Apple Mobile Device Service for AFC is not installed. Install Apple Devices from Microsoft Store or Apple’s official iTunes, then restart Windows."),
        (@"^(?<name>.+)은\(는\) Windows 탐색기에서 감지되지만 Apple Mobile Device Service가 실행 중이 아닙니다\. services\.msc에서 해당 서비스를 시작한 뒤 다시 새로고침하세요\.$", "${name} is detected in Windows Explorer, but Apple Mobile Device Service is not running. Start the service in services.msc, then refresh."),
        (@"^(?<name>.+)은\(는\) Windows 탐색기에서 감지되지만 AFC 통신이 응답하지 않습니다\. Apple Mobile Device Service를 다시 시작하고 USB 케이블을 재연결하세요\.$", "${name} is detected in Windows Explorer, but AFC is not responding. Restart Apple Mobile Device Service and reconnect the USB cable."),
        (@"^(?<count>[\d,]+)대를 찾았습니다\. 장치를 선택하면 사진을 불러옵니다\.$", "Found ${count} devices. Select a device to load photos."),

        (@"^정밀 검사 중 · (?<file>[\s\S]+)$", "Precise analysis · ${file}"),
        (@"^증분 비교 중 · (?<file>[\s\S]+)$", "Incremental comparison · ${file}"),
        (@"^검사 (?<processed>[\d,]+)/(?<total>[\d,]+)$", "Checked ${processed}/${total}"),
        (@"^신규 (?<new>[\d,]+) · 누락 (?<missing>[\d,]+) · 변경 (?<changed>[\d,]+) · 정상 (?<current>[\d,]+)$", "New ${new} · Missing ${missing} · Changed ${changed} · Current ${current}"),
        (@"^사진 (?<photos>[\d,]+)개/(?<photoSize>[^·\r\n]+) · 영상 (?<videos>[\d,]+)개/(?<videoSize>[^·\r\n]+) · 보조·기타 (?<auxiliary>[\d,]+)개/(?<auxiliarySize>[^\r\n]+)\r?\n(?<extensions>[^\r\n]*)\r?\n촬영/수정 기간 날짜 정보 없음$", "Photos ${photos}/${photoSize} · Videos ${videos}/${videoSize} · Sidecar/other ${auxiliary}/${auxiliarySize}\n${extensions}\nCapture/modified period: No date information"),
        (@"^사진 (?<photos>[\d,]+)개/(?<photoSize>[^·\r\n]+) · 영상 (?<videos>[\d,]+)개/(?<videoSize>[^·\r\n]+) · 보조·기타 (?<auxiliary>[\d,]+)개/(?<auxiliarySize>[^\r\n]+)\r?\n(?<extensions>[^\r\n]*)\r?\n촬영/수정 기간 (?<range>\d{4}-\d{2}-\d{2} ~ \d{4}-\d{2}-\d{2})$", "Photos ${photos}/${photoSize} · Videos ${videos}/${videoSize} · Sidecar/other ${auxiliary}/${auxiliarySize}\n${extensions}\nCapture/modified period: ${range}"),
        (@"^AFC 원본 총 (?<total>[\d,]+)개 · (?<totalSize>[^·\r\n]+) · 사진 (?<photos>[\d,]+)개/(?<photoSize>[^·\r\n]+) · 영상 (?<videos>[\d,]+)개/(?<videoSize>[^·\r\n]+) · 보조·기타 (?<auxiliary>[\d,]+)개/(?<auxiliarySize>[^\r\n]+)$", "AFC source: ${total} files · ${totalSize} · Photos ${photos}/${photoSize} · Videos ${videos}/${videoSize} · Sidecar/other ${auxiliary}/${auxiliarySize}"),
        (@"^사진 (?<photos>[\d,]+)개/(?<photoSize>[^·\r\n]+) · 영상 (?<videos>[\d,]+)개/(?<videoSize>[^·\r\n]+) · 보조·기타 (?<auxiliary>[\d,]+)개/(?<auxiliarySize>[^\r\n]+)$", "Photos ${photos}/${photoSize} · Videos ${videos}/${videoSize} · Sidecar/other ${auxiliary}/${auxiliarySize}"),
        (@"^AFC 원본 (?<total>[\d,]+)개 · 백업 확인 (?<backedUp>[\d,]+)개 · 필요 (?<required>[\d,]+)개$", "AFC source ${total} · Backed up ${backedUp} · Required ${required}"),
        (@"^전체 (?<total>[\d,]+)개 중 백업 필요 (?<required>[\d,]+)개를 확인했습니다\.$", "Found ${required} of ${total} files need backup."),

        (@"^PTP (?<total>[\d,]+)개 · AFC/기존 보충본과 모두 일치$", "PTP ${total} files · All match the AFC or existing supplemental backup"),
        (@"^(?<name>[^\r\n]+)의 PTP 항목 (?<total>[\d,]+)개를 검사했습니다\.\r?\n\r?\nAFC 백업 또는 기존 PTP 보충본과 모두 대응되어 추가 복사가 필요하지 않습니다\.$", "Checked ${total} PTP items from ${name}.\n\nAll items match the AFC or existing PTP supplemental backup; no additional copies are needed."),
        (@"^장치: (?<name>[^\r\n]+)\r?\nPTP 전체: (?<total>[\d,]+)개 · (?<totalSize>[^\r\n]+)\r?\nAFC/기존 보충본과 완전 일치: (?<covered>[\d,]+)묶음\r?\n일부만 일치: (?<partial>[\d,]+)묶음\r?\n새 항목: (?<missing>[\d,]+)묶음\r?\n\r?\n보충 전송: (?<selected>[\d,]+)개 · (?<selectedSize>[^\r\n]+)\r?\n\r?\n일부만 일치하는 묶음은 안전을 위해 가져온 뒤 SHA-256으로 실제 중복을 제거합니다\. 계속할까요\?$", "Device: ${name}\nPTP total: ${total} · ${totalSize}\nExact matches in AFC/existing supplemental backup: ${covered} groups\nPartial matches: ${partial} groups\nNew items: ${missing} groups\n\nSupplemental transfer: ${selected} · ${selectedSize}\n\nPartially matching groups will be imported and exact duplicates removed with SHA-256. Continue?"),
        (@"^가져옴 (?<imported>[\d,]+) · 저장 (?<saved>[\d,]+) · SHA-256 중복 제거 (?<removed>[\d,]+)$", "Imported ${imported} · Saved ${saved} · SHA-256 duplicates removed ${removed}"),
        (@"^PTP 보충 백업을 완료했습니다\.\r?\n\r?\n가져온 파일: (?<imported>[\d,]+)개 · (?<bytes>[^\r\n]+)\r?\n새로 저장: (?<saved>[\d,]+)개\r?\nSHA-256 완전 일치로 제거: (?<removed>[\d,]+)개\r?\n\r?\n저장 위치: (?<path>[\s\S]+)$", "PTP supplemental backup is complete.\n\nImported files: ${imported} · ${bytes}\nNewly saved: ${saved}\nRemoved as exact SHA-256 matches: ${removed}\n\nDestination: ${path}"),
        (@"^PTP 보충 백업 실패: (?<message>[\s\S]+?)\r?\n\r?\niPhone/iPad 잠금을 풀고 Windows 탐색기에 Internal Storage가 보이는지 확인해 주세요\.$", "PTP supplemental backup failed: ${message}\n\nUnlock the iPhone/iPad and confirm that Internal Storage is visible in Windows Explorer."),
        (@"^ADB (?<total>[\d,]+)개 · 모두 백업됨$", "ADB ${total} files · All backed up"),
        (@"^선택한 Android 폴더의 (?<total>[\d,]+)개 파일이 기존 ADB 백업과 모두 일치합니다\.\r?\n\r?\n저장 위치: (?<path>[\s\S]+)$", "All ${total} files in the selected Android folders match the existing ADB backup.\n\nDestination: ${path}"),
        (@"^장치: (?<name>[^\r\n]+)\r?\n검사 폴더: (?<folders>[^\r\n]+)\r?\n전체: (?<total>[\d,]+)개 · (?<totalSize>[^\r\n]+)\r?\n기존 완료: (?<existing>[\d,]+)개 · (?<existingSize>[^\r\n]+)\r?\n이번에 ADB Pull: (?<pending>[\d,]+)개 · (?<pendingSize>[^\r\n]+)\r?\n\r?\n완료 파일은 다음 실행에서 건너뜁니다\. 중단 시 전송 중이던 한 파일만 처음부터 다시 받습니다\. 계속할까요\?$", "Device: ${name}\nFolders scanned: ${folders}\nTotal: ${total} · ${totalSize}\nPreviously completed: ${existing} · ${existingSize}\nADB Pull this time: ${pending} · ${pendingSize}\n\nCompleted files are skipped next time. If interrupted, only the file in progress restarts from the beginning. Continue?"),
        (@"^Android ADB Pull 백업을 완료했습니다\.\r?\n\r?\n새로 복사: (?<completed>[\d,]+)개 · (?<bytes>[^\r\n]+)\r?\n실행 중 건너뜀: (?<skipped>[\d,]+)개\r?\n\r?\n저장 위치: (?<path>[\s\S]+)$", "Android ADB Pull backup is complete.\n\nNewly copied: ${completed} · ${bytes}\nSkipped during this run: ${skipped}\n\nDestination: ${path}"),
        (@"^Android ADB Pull 백업 실패: (?<message>[\s\S]+?)\r?\n\r?\nUSB 디버깅, 휴대폰의 RSA 허용 상태, 케이블 연결을 확인해 주세요\.$", "Android ADB Pull backup failed: ${message}\n\nCheck USB debugging, RSA authorization on the phone, and the cable connection."),
        (@"^MTP (?<total>[\d,]+)개 · 기존 Android 백업과 모두 일치$", "MTP ${total} files · All match the existing Android backup"),
        (@"^(?<name>[^\r\n]+)에서 찾은 사진·영상 (?<total>[\d,]+)개가 기존 Android 백업과 모두 대응됩니다\.$", "All ${total} photos and videos found on ${name} match the existing Android backup."),
        (@"^장치: (?<name>[^\r\n]+)\r?\nMTP 전체: (?<total>[\d,]+)개 · (?<totalSize>[^\r\n]+)\r?\n기존 백업과 완전 일치: (?<covered>[\d,]+)묶음\r?\n일부만 일치: (?<partial>[\d,]+)묶음\r?\n새 항목: (?<missing>[\d,]+)묶음\r?\n\r?\n이번에 복사: (?<selected>[\d,]+)개 · (?<selectedSize>[^\r\n]+)\r?\n\r?\n일부 일치 항목은 전송 후 SHA-256으로 완전 중복을 제거합니다\. 계속할까요\?$", "Device: ${name}\nMTP total: ${total} · ${totalSize}\nExact matches in existing backup: ${covered} groups\nPartial matches: ${partial} groups\nNew items: ${missing} groups\n\nCopy this time: ${selected} · ${selectedSize}\n\nPartially matching items will be transferred and exact duplicates removed with SHA-256. Continue?"),
        (@"^Android MTP 백업을 완료했습니다\.\r?\n\r?\n가져온 파일: (?<imported>[\d,]+)개 · (?<bytes>[^\r\n]+)\r?\n새로 저장: (?<saved>[\d,]+)개\r?\nSHA-256 완전 일치로 제거: (?<removed>[\d,]+)개\r?\n\r?\n저장 위치: (?<path>[\s\S]+)$", "Android MTP backup is complete.\n\nImported files: ${imported} · ${bytes}\nNewly saved: ${saved}\nRemoved as exact SHA-256 matches: ${removed}\n\nDestination: ${path}"),
        (@"^Android MTP 백업 실패: (?<message>[\s\S]+?)\r?\n\r?\n휴대폰 잠금을 풀고 USB 알림에서 ‘파일 전송’을 선택했는지 확인해 주세요\.$", "Android MTP backup failed: ${message}\n\nUnlock the phone and confirm that File transfer is selected in the USB notification."),
        (@"^새로 전송: (?<completed>[\d,]+)개 · (?<bytes>[^\r\n]+)\r?\n건너뜀: (?<skipped>[\d,]+)개\r?\n실패: (?<failed>[\d,]+)개\r?\n\r?\n대상: (?<destination>[^\r\n]+)\r?\n\r?\nAndroid 갤러리가 바로 갱신되지 않으면 갤러리 앱을 다시 열어 주세요\.$", "Newly transferred: ${completed} · ${bytes}\nSkipped: ${skipped}\nFailed: ${failed}\n\nDestination: ${destination}\n\nIf the Android gallery does not update immediately, reopen the Gallery app."),
        (@"^새로 전송: (?<completed>[\d,]+)개 · (?<bytes>[^\r\n]+)\r?\n건너뜀: (?<skipped>[\d,]+)개\r?\n실패: (?<failed>[\d,]+)개\r?\n\r?\n대상: (?<destination>[^\r\n]+)\r?\n\r?\niCloud for Windows가 업로드를 마치면 iPhone/iPad 사진 앱에 나타납니다\.$", "Newly transferred: ${completed} · ${bytes}\nSkipped: ${skipped}\nFailed: ${failed}\n\nDestination: ${destination}\n\nThe files will appear in Photos on iPhone/iPad after iCloud for Windows finishes uploading."),
        (@"^새로 전송: (?<completed>[\d,]+)개 · (?<bytes>[^\r\n]+)\r?\n건너뜀: (?<skipped>[\d,]+)개\r?\n실패: (?<failed>[\d,]+)개\r?\n\r?\n대상: (?<destination>[^\r\n]+)\r?\n\r?\n이제 Apple Devices 앱 → 기기 → 사진에서 이 폴더를 선택하고 ‘적용’을 누르세요\.$", "Newly transferred: ${completed} · ${bytes}\nSkipped: ${skipped}\nFailed: ${failed}\n\nDestination: ${destination}\n\nNow open Apple Devices, go to Device → Photos, select this folder, and click Apply."),

        (@"^MTP 사진·영상 목록 읽는 중 · (?<count>[\d,]+)개$", "Reading MTP photo and video list · ${count} files"),
        (@"^MTP 목록 불러오기 완료 · (?<count>[\d,]+)개$", "MTP list loaded · ${count} files"),
        (@"^PTP 사진·영상 목록 읽는 중 · (?<count>[\d,]+)개$", "Reading PTP photo and video list · ${count} files"),
        (@"^PTP 보충 대상 (?<count>[\d,]+)개를 찾았습니다\.$", "Found ${count} PTP supplemental files."),
        (@"^PTP 보충 전송 중 · (?<processed>[\d,]+)/(?<total>[\d,]+)$", "Transferring PTP supplemental files · ${processed}/${total}"),
        (@"^ADB 검사 완료 · 전체 (?<total>[\d,]+)개 · 새로 받을 파일 (?<pending>[\d,]+)개$", "ADB analysis complete · ${total} total · ${pending} new files"),
        (@"^ADB 목록 불러오기 완료 · (?<count>[\d,]+)개$", "ADB list loaded · ${count} files"),
        (@"^ADB Pull 전송 중 · (?<file>[\s\S]+)$", "ADB Pull in progress · ${file}"),
        (@"^ADB 연결 재시도 (?<attempt>[\d,]+)/(?<total>[\d,]+) · (?<file>[\s\S]+)$", "Retrying ADB connection ${attempt}/${total} · ${file}"),
        (@"^Android로 전송 중 · (?<file>[\s\S]+)$", "Transferring to Android · ${file}"),
        (@"^연결 재시도 (?<attempt>[\d,]+)/(?<total>[\d,]+) · (?<file>[\s\S]+)$", "Retrying connection ${attempt}/${total} · ${file}"),
        (@"^완료 · (?<file>[\s\S]+)$", "Completed · ${file}"),

        (@"^처리 (?<processed>[\d,]+)/(?<total>[\d,]+) · 완료 (?<completed>[\d,]+) · 건너뜀 (?<skipped>[\d,]+) · 실패 (?<failed>[\d,]+) · (?<processedBytes>[^·]+) / (?<totalBytes>[^·]+) · (?<speed>[^·]+)/s · 남은 약 (?<hours>\d+)시간 (?<minutes>\d+)분$", "Processed ${processed}/${total} · Completed ${completed} · Skipped ${skipped} · Failed ${failed} · ${processedBytes} / ${totalBytes} · ${speed}/s · About ${hours} hr ${minutes} min remaining"),
        (@"^처리 (?<processed>[\d,]+)/(?<total>[\d,]+) · 완료 (?<completed>[\d,]+) · 건너뜀 (?<skipped>[\d,]+) · 실패 (?<failed>[\d,]+) · (?<processedBytes>[^·]+) / (?<totalBytes>[^·]+) · (?<speed>[^·]+)/s · 남은 약 (?<minutes>\d+)분 (?<seconds>\d+)초$", "Processed ${processed}/${total} · Completed ${completed} · Skipped ${skipped} · Failed ${failed} · ${processedBytes} / ${totalBytes} · ${speed}/s · About ${minutes} min ${seconds} sec remaining"),
        (@"^처리 (?<processed>[\d,]+)/(?<total>[\d,]+) · 완료 (?<completed>[\d,]+) · 건너뜀 (?<skipped>[\d,]+) · 실패 (?<failed>[\d,]+) · (?<processedBytes>[^·]+) / (?<totalBytes>[^·]+) · (?<speed>[^·]+)/s · 남은 약 (?<seconds>\d+)초$", "Processed ${processed}/${total} · Completed ${completed} · Skipped ${skipped} · Failed ${failed} · ${processedBytes} / ${totalBytes} · ${speed}/s · About ${seconds} sec remaining"),
        (@"^처리 (?<processed>[\d,]+)/(?<total>[\d,]+) · 완료 (?<completed>[\d,]+) · 건너뜀 (?<skipped>[\d,]+) · 실패 (?<failed>[\d,]+) · (?<bytes>[\s\S]+)$", "Processed ${processed}/${total} · Completed ${completed} · Skipped ${skipped} · Failed ${failed} · ${bytes}"),
        (@"^ADB 미리보기를 불러오지 못했습니다\.\r?\n(?<message>[\s\S]+)$", "Could not load the ADB preview.\n${message}"),
        (@"^미리보기를 불러오지 못했습니다\.\r?\n(?<message>[\s\S]+)$", "Could not load the preview.\n${message}"),
        (@"^(?<count>[\d,]+)개 확인 · (?<size>[^·\r\n]+) · (?<rate>[\d,.]+)개/초$", "Checked ${count} · ${size} · ${rate} items/s"),
        (@"^(?<count>[\d,]+)개 확인 · (?<rate>[\d,.]+)개/초$", "Checked ${count} · ${rate} items/s"),
        (@"^원본 항목 확인 중 · (?<size>[^·\r\n]+) · (?<speed>[^·\r\n]+)/초$", "Checking source items · ${size} · ${speed}/s"),
        (@"^원본 항목 확인 중 · (?<size>[^\r\n]+)$", "Checking source items · ${size}"),
        (@"^경과 (?<time>[^·]+) · 완료 처리 중$", "Elapsed ${time} · Finalizing"),
        (@"^경과 (?<time>[^·]+) · 예상 시간 계산 중$", "Elapsed ${time} · Calculating ETA"),
        (@"^경과 (?<time>[^·]+) · 남은 약 (?<remaining>\d{2}:\d{2}(?::\d{2})?)$", "Elapsed ${time} · About ${remaining} remaining"),
        (@"^(?<date>\d{4}-\d{2}-\d{2} \d{2}:\d{2}) · Apple AFC 원본 백업$", "${date} · Apple AFC Original Backup"),
        (@"^(?<date>\d{4}-\d{2}-\d{2} \d{2}:\d{2}) · Apple PTP 보충 백업$", "${date} · Apple PTP Supplemental Backup"),
        (@"^Apple AFC 원본 백업 · (?<count>[\d,]+)개 저장$", "Apple AFC Original Backup · ${count} files saved"),
        (@"^Apple PTP 보충 백업 · (?<count>[\d,]+)개 저장$", "Apple PTP Supplemental Backup · ${count} files saved"),
        (@"^(?<method>[^\r\n]+) · (?<count>[\d,]+)개 저장$", "${method} · ${count} files saved"),
        (@"^새 파일 (?<new>[\d,]+)개\r?\n건너뜀 (?<skipped>[\d,]+)개\r?\n오류 파일 (?<failed>[\d,]+)개$", "New files ${new}\nSkipped ${skipped}\nErrors ${failed}"),

        (@"^ADB 준비됨 · (?<path>.+)$", "ADB ready · ${path}"),
        (@"^(?<name>.+) 연결됨$", "${name} connected"),
        (@"^연결됨 · (?<name>.+)$", "Connected · ${name}"),
        (@"^ADB에서 사진과 영상 (?<count>[\d,]+)개를 불러왔습니다\.$", "Loaded ${count} photos and videos with ADB."),
        (@"^MTP 카메라 폴더에서 사진과 영상 (?<count>[\d,]+)개를 불러왔습니다\.$", "Loaded ${count} photos and videos from the MTP camera folder."),
        (@"^MTP 전체 저장소에서 사진과 영상 (?<count>[\d,]+)개를 불러왔습니다\.$", "Loaded ${count} photos and videos from all MTP storage."),
        (@"^(?<name>.+)에서 사진과 영상 (?<count>[\d,]+)개를 불러왔습니다\.$", "Loaded ${count} photos and videos from ${name}."),
        (@"^(?<name>.+)에서 (?<count>[\d,]+)개를 불러왔습니다\.$", "Loaded ${count} files from ${name}."),
        (@"^저장된 (?<source>ADB|MTP) 목록 (?<count>[\d,]+)개를 즉시 불러왔습니다\.$", "Loaded ${count} cached ${source} items immediately."),
        (@"^(?<source>ADB|MTP) 캐시 · 방금 갱신 · (?<size>.+)$", "${source} cache · Updated just now · ${size}"),
        (@"^(?<source>ADB|MTP) 캐시 · (?<minutes>\d+)분 전 갱신 · (?<size>.+)$", "${source} cache · Updated ${minutes} min ago · ${size}"),
        (@"^(?<source>ADB|MTP) 캐시 · (?<hours>\d+)시간 전 갱신 · (?<size>.+)$", "${source} cache · Updated ${hours} hr ago · ${size}"),
        (@"^(?<source>ADB|MTP) 캐시 · (?<date>\d{4}-\d{2}-\d{2} \d{2}:\d{2}) 갱신 · (?<size>.+)$", "${source} cache · Updated ${date} · ${size}"),
        (@"^(?<count>[\d,]+)개 선택 · (?<size>.+)$", "${count} selected · ${size}"),
        (@"^전체 (?<total>[\d,]+)개 · 선택 (?<selected>[\d,]+)개", "Total ${total} · Selected ${selected}"),
        (@"^완료 (?<completed>[\d,]+)개 · 건너뜀 (?<skipped>[\d,]+)개 · 실패 (?<failed>[\d,]+)개$", "Completed ${completed} · Skipped ${skipped} · Failed ${failed}"),
        (@"^완료 (?<completed>[\d,]+) · 건너뜀 (?<skipped>[\d,]+) · 실패 (?<failed>[\d,]+)$", "Completed ${completed} · Skipped ${skipped} · Failed ${failed}"),
        (@"^완료 (?<completed>[\d,]+) · 건너뜀 (?<skipped>[\d,]+) · (?<size>.+)$", "Completed ${completed} · Skipped ${skipped} · ${size}"),
        (@"^복사 대상 (?<count>[\d,]+)개 · (?<size>.+)$", "To copy ${count} · ${size}"),
        (@"^보충 대상 (?<count>[\d,]+)개 · (?<size>.+)$", "Supplemental ${count} · ${size}"),
        (@"^원본 (?<count>[\d,]+)개 확인됨$", "${count} source files found"),
        (@"^사진 목록 읽는 중 · (?<count>[\d,]+)개$", "Reading photo list · ${count} files"),
        (@"^(?<count>[\d,]+)개 확인 · (?<path>.+)$", "Checked ${count} · ${path}"),
        (@"^ADB 원본 (?<count>[\d,]+)개 · (?<size>.+)$", "ADB source ${count} · ${size}"),
        (@"^MTP 원본 (?<count>[\d,]+)개 · (?<size>.+)$", "MTP source ${count} · ${size}"),
        (@"^Android MTP 장치 (?<count>[\d,]+)대 발견$", "${count} Android MTP devices found"),
        (@"^Android MTP 장치 (?<count>[\d,]+)대를 찾았습니다\.$", "Found ${count} Android MTP devices."),
        (@"^Apple 장치 (?<count>[\d,]+)대 발견$", "${count} Apple devices found"),
        (@"^Apple 장치 (?<count>[\d,]+)대 감지$", "${count} Apple devices detected"),
        (@"^사용 가능한 Android 장치 (?<count>[\d,]+)대를 찾았습니다\.$", "Found ${count} available Android devices."),
        (@"^(?<prefix>ADB|MTP|Android|Apple) (?<kind>검색|장치 검색) 실패: (?<message>.+)$", "${prefix} search failed: ${message}"),
        (@"^(?<prefix>Android ADB Pull|Android MTP|PTP 보충) 백업 실패: (?<message>[\s\S]+)$", "${prefix} backup failed: ${message}"),
        (@"^PC 파일을 휴대폰으로 보내지 못했습니다: (?<message>.+)$", "Could not send PC files to the phone: ${message}"),
        (@"^백업 상태 검사 실패: (?<message>.+)$", "Backup analysis failed: ${message}"),
        (@"^백업을 계속할 수 없습니다: (?<message>.+)$", "Cannot continue backup: ${message}"),
        (@"^폴더에서 파일을 읽지 못했습니다: (?<message>.+)$", "Could not read files from the folder: ${message}"),
        (@"^휴대폰으로 보낼 파일 (?<count>[\d,]+)개를 추가했습니다\.$", "Added ${count} files to send to the phone."),
        (@"^경과 (?<time>[^·]+) · (?<remaining>.+)$", "Elapsed ${time} · ${remaining}"),
        (@"^예상 (?<percent>[\d.]+)%$", "Estimated ${percent}%"),
        (@"^필요 (?<count>[\d,]+)개$", "Required ${count}"),
        (@"^백업 필요 (?<count>[\d,]+)개 · (?<size>.+)$", "Backup required ${count} · ${size}"),
        (@"^마지막 백업: (?<date>.+)$", "Last backup: ${date}"),
        (@"^(?<count>[\d,]+)개$", "${count}")
    ];
}
