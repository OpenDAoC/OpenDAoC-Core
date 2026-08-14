!include FileFunc.nsh
!include LogicLib.nsh
!include nsDialogs.nsh

!define BLACKTHORN_OWNERSHIP_MANIFEST "blackthorn-launcher-files.txt"

; electron-builder's default force-run path uses ExecShellAsUser so a normal
; installer can return to the interactive user. During a silent update,
; however, the installer is already running elevated and the launcher itself
; requires administrator rights. Starting it as the non-elevated user would
; cause a second UAC prompt on the automatic restart. Launch the updated app
; directly from the completed elevated install section and exit before the
; default non-elevated force-run path is reached.
!macro customInstall
  ${if} ${isForceRun}
    Exec '"$appExe" --updated'
    SetErrorLevel 0
    Quit
  ${endif}
!macroend

; Keep the install directory separate from the DAoC game directory. With the
; assisted installer, selecting C:\Blackthorn therefore resolves to
; C:\Blackthorn\Blackthorn Launcher.
!ifdef APP_FILENAME
  !undef APP_FILENAME
!endif
!define APP_FILENAME "Blackthorn Launcher"

Var BlackthornInstallPathDialog
Var BlackthornInstallPathInput
Var BlackthornInstallPathBrowse
Var BlackthornInstallPathError
Var BlackthornInstallPathCandidate
Var BlackthornForbiddenRoot
Var BlackthornForbiddenLabel
Var BlackthornLegacyInstallRoot
Var BlackthornLegacyInstallPath
Var BlackthornLegacyInstallCandidate
Var BlackthornLegacyInstallCandidateIndex
Var BlackthornOwnedPath
Var BlackthornOwnedPathLength
Var BlackthornOwnedPathIndex
Var BlackthornOwnedPathChar
Var BlackthornOwnedPathNextChar

; Only remove files that were part of a launcher package. This macro replaces
; electron-builder's default recursive removal, which would also delete game
; files placed next to the launcher. The manifest is generated from the
; packed Windows application directory by build/after-pack.mjs.
!macro customRemoveFiles
  StrCpy $0 "$INSTDIR\${BLACKTHORN_OWNERSHIP_MANIFEST}"
  IfFileExists "$0" 0 BlackthornOwnedFilesDone

  FileOpen $1 "$0" r
  IfErrors BlackthornOwnedFilesDone

BlackthornOwnedFilesRead:
  ClearErrors
  FileRead $1 $2
  IfErrors BlackthornOwnedFilesClose

  StrCpy $BlackthornOwnedPath "$2"
  Call un.BlackthornIsSafeOwnedPath
  ${if} $0 == 1
    Delete "$INSTDIR\$BlackthornOwnedPath"
  ${endif}
  Goto BlackthornOwnedFilesRead

BlackthornOwnedFilesClose:
  FileClose $1

  ; These files are added by electron-builder's installer and therefore are
  ; outside APP_BUILD_DIR and cannot be included in the generated manifest.
  Delete "$INSTDIR\${UNINSTALL_FILENAME}"
  Delete "$INSTDIR\uninstallerIcon.ico"
  Delete "$INSTDIR\${BLACKTHORN_OWNERSHIP_MANIFEST}"

BlackthornOwnedFilesDone:
!macroend

Function un.BlackthornIsSafeOwnedPath
  StrLen $BlackthornOwnedPathLength "$BlackthornOwnedPath"
  ${if} $BlackthornOwnedPathLength == 0
    StrCpy $0 0
    Return
  ${endIf}

  ; The build-generated manifest contains relative paths with forward slashes.
  ; Reject absolute paths, drive-qualified paths, backslashes, and parent
  ; traversal before combining a manifest entry with $INSTDIR.
  StrCpy $BlackthornOwnedPathChar "$BlackthornOwnedPath" 1
  StrCmp "$BlackthornOwnedPathChar" "/" BlackthornUnsafeOwnedPath
  StrCmp "$BlackthornOwnedPathChar" "\" BlackthornUnsafeOwnedPath
  StrCmp "$BlackthornOwnedPathChar" "." BlackthornUnsafeOwnedPath

  StrCpy $BlackthornOwnedPathIndex 0
BlackthornOwnedPathCheck:
  ${if} $BlackthornOwnedPathIndex >= $BlackthornOwnedPathLength
    StrCpy $0 1
    Return
  ${endIf}

  StrCpy $BlackthornOwnedPathChar "$BlackthornOwnedPath" 1 $BlackthornOwnedPathIndex
  StrCmp "$BlackthornOwnedPathChar" ":" BlackthornUnsafeOwnedPath
  StrCmp "$BlackthornOwnedPathChar" "\" BlackthornUnsafeOwnedPath

  ${if} $BlackthornOwnedPathChar == "."
    IntOp $0 $BlackthornOwnedPathIndex + 1
    ${if} $0 < $BlackthornOwnedPathLength
      StrCpy $BlackthornOwnedPathNextChar "$BlackthornOwnedPath" 1 $0
      StrCmp "$BlackthornOwnedPathNextChar" "." BlackthornUnsafeOwnedPath
    ${endIf}
  ${endIf}

  IntOp $BlackthornOwnedPathIndex $BlackthornOwnedPathIndex + 1
  Goto BlackthornOwnedPathCheck

BlackthornUnsafeOwnedPath:
  StrCpy $0 0
FunctionEnd

; Versions without an ownership manifest use electron-builder's standard
; update uninstaller, which recursively removes its entire $INSTDIR. Point
; that old uninstaller at a new, empty launcher directory before it runs. The
; old install is intentionally left untouched because it may contain game
; files and there is no safe way to distinguish them from legacy launcher
; files. The next install creates the ownership manifest for future updates.
!macro blackthornMigrateLegacyInstall root
  ReadRegStr $0 ${root} "${INSTALL_REGISTRY_KEY}" InstallLocation
  ${if} $0 != ""
    ${ifNot} ${FileExists} "$0\${BLACKTHORN_OWNERSHIP_MANIFEST}"
      StrCpy $BlackthornLegacyInstallRoot "$0"
      Call BlackthornChooseLegacyInstallPath
      WriteRegStr ${root} "${INSTALL_REGISTRY_KEY}" InstallLocation "$BlackthornLegacyInstallPath"
    ${endIf}
  ${endIf}
!macroend

Function BlackthornChooseLegacyInstallPath
  StrCpy $BlackthornLegacyInstallCandidate "$BlackthornLegacyInstallRoot\Blackthorn Launcher"
  StrCpy $BlackthornLegacyInstallCandidateIndex 0

BlackthornLegacyInstallPathCheck:
  ; Never reuse an existing directory without a manifest: it may contain
  ; player files even if its name looks like a launcher directory.
  ${if} ${FileExists} "$BlackthornLegacyInstallCandidate\*.*"
    IntOp $BlackthornLegacyInstallCandidateIndex $BlackthornLegacyInstallCandidateIndex + 1
    StrCpy $BlackthornLegacyInstallCandidate "$BlackthornLegacyInstallRoot\Blackthorn Launcher (migrated $BlackthornLegacyInstallCandidateIndex)"
    Goto BlackthornLegacyInstallPathCheck
  ${endIf}

  StrCpy $BlackthornLegacyInstallPath "$BlackthornLegacyInstallCandidate"
FunctionEnd

!macro preInit
  !insertmacro blackthornMigrateLegacyInstall HKLM
  !insertmacro blackthornMigrateLegacyInstall HKCU
!macroend

; electron-builder runs this after its normal install-mode initialization. A
; fresh install therefore starts at the system drive root, even when Windows
; is installed on a drive other than C:.
!macro customInit
  ${if} $perMachineInstallationFolder == ""
    ${GetRoot} "$WINDIR" $0
    StrCpy $INSTDIR "$0\Blackthorn\${APP_FILENAME}"
  ${endif}
!macroend

; electron-builder's standard directory page treats the entered value as a
; base directory and appends APP_FILENAME before installation. That prevents
; users from entering an exact custom path, so the standard page is disabled in
; electron-builder.yml and this page handles both browsing and editing.
!macro customPageAfterChangeDir
  Page custom BlackthornInstallPathPage BlackthornInstallPathPageLeave
!macroend

!macro blackthornCheckForbiddenRoot root label
  StrCpy $BlackthornForbiddenRoot "${root}"
  StrCpy $BlackthornForbiddenLabel "${label}"
  Call BlackthornCheckForbiddenRoot
  ${if} $BlackthornInstallPathError != ""
    Return
  ${endif}
!macroend

!macro blackthornCheckForbiddenExact root label
  StrCpy $BlackthornForbiddenRoot "${root}"
  StrCpy $BlackthornForbiddenLabel "${label}"
  Call BlackthornCheckForbiddenExact
  ${if} $BlackthornInstallPathError != ""
    Return
  ${endif}
!macroend

Function BlackthornCheckForbiddenRoot
  ; Match the protected directory itself, or a child of it. The prefix check
  ; includes the path separator so e.g. C:\\Program Files 2 remains valid.
  StrCmp "$BlackthornInstallPathCandidate" "$BlackthornForbiddenRoot" 0 +3
    StrCpy $BlackthornInstallPathError "$BlackthornForbiddenLabel"
    Return

  StrLen $0 "$BlackthornForbiddenRoot"
  IntOp $0 $0 + 1
  StrCpy $1 "$BlackthornInstallPathCandidate" $0
  StrCpy $2 "$BlackthornForbiddenRoot\"
  StrCmp "$1" "$2" 0 +3
    StrCpy $BlackthornInstallPathError "$BlackthornForbiddenLabel"
    Return
FunctionEnd

Function BlackthornCheckForbiddenExact
  ; Users is a protected root, but normal user-owned folders below it (for
  ; example C:\\Users\\Tom\\Pictures) are valid installation locations.
  StrCmp "$BlackthornInstallPathCandidate" "$BlackthornForbiddenRoot" 0 +3
    StrCpy $BlackthornInstallPathError "$BlackthornForbiddenLabel"
    Return
FunctionEnd

Function BlackthornValidateInstallPath
  StrCpy $BlackthornInstallPathError ""
  StrCpy $BlackthornInstallPathCandidate "$INSTDIR"

  ; Do not allow installing directly into a drive root.
  ${GetRoot} "$INSTDIR" $0
  StrCmp "$INSTDIR" "$0" 0 +3
    StrCpy $BlackthornInstallPathError "a drive root"
    Return

  ; Block the active Windows directory and the standard protected folders on
  ; the selected drive. The Users root itself is blocked, while normal user
  ; folders below it remain available.
  !insertmacro blackthornCheckForbiddenRoot "$WINDIR" "the Windows directory"
  ${GetRoot} "$INSTDIR" $0
  !insertmacro blackthornCheckForbiddenExact "$0Users" "the Users directory"
  !insertmacro blackthornCheckForbiddenRoot "$0Program Files" "Program Files"
  !insertmacro blackthornCheckForbiddenRoot "$0Program Files (x86)" "Program Files (x86)"
  !insertmacro blackthornCheckForbiddenRoot "$0ProgramData" "the ProgramData directory"
  !insertmacro blackthornCheckForbiddenRoot "$0Recovery" "the Recovery directory"
  !insertmacro blackthornCheckForbiddenRoot "$0System Volume Information" "the System Volume Information directory"
FunctionEnd

Function BlackthornEnsureLauncherFolder
  ; Browse selects a base folder. Add the product folder once, but do not
  ; duplicate it when the user browses directly to that folder.
  StrLen $0 "${APP_FILENAME}"
  StrLen $1 "$INSTDIR"
  ${if} $1 >= $0
    IntOp $2 $1 - $0
    StrCpy $3 "$INSTDIR" $0 $2
    StrCmp "$3" "${APP_FILENAME}" BlackthornEnsureLauncherFolderDone
  ${endif}
  StrCpy $INSTDIR "$INSTDIR\${APP_FILENAME}"
BlackthornEnsureLauncherFolderDone:
FunctionEnd

Function BlackthornInstallPathPage
  nsDialogs::Create 1018
  Pop $BlackthornInstallPathDialog
  ${if} $BlackthornInstallPathDialog == error
    Abort
  ${endif}

  ${NSD_CreateLabel} 0 0 100% 24u "Choose the Blackthorn Launcher installation folder:"
  Pop $0
  ${NSD_CreateText} 0 28u 78% 14u "$INSTDIR"
  Pop $BlackthornInstallPathInput
  ${NSD_CreateButton} 80% 28u 20% 14u "Browse..."
  Pop $BlackthornInstallPathBrowse
  ${NSD_OnClick} $BlackthornInstallPathBrowse BlackthornBrowseInstallPath
  ${NSD_CreateLabel} 0 52u 100% 56u "The path above is used exactly as entered. When you browse for a base folder, Blackthorn Launcher is added automatically. Windows system folders, Program Files, protected system folders, and the Users root cannot be used."
  Pop $0
  nsDialogs::Show
FunctionEnd

Function BlackthornBrowseInstallPath
  ${NSD_GetText} $BlackthornInstallPathInput $0
  nsDialogs::SelectFolderDialog "Select a base installation folder" "$0"
  Pop $1
  StrCmp "$1" "error" 0 +2
    Return

  StrCpy $INSTDIR "$1"
  Call BlackthornEnsureLauncherFolder
  ${NSD_SetText} $BlackthornInstallPathInput "$INSTDIR"
FunctionEnd

Function BlackthornInstallPathPageLeave
  ${NSD_GetText} $BlackthornInstallPathInput $INSTDIR
  Call BlackthornValidateInstallPath
  ${if} $BlackthornInstallPathError != ""
    MessageBox MB_ICONSTOP|MB_OK "Please choose a different installation folder. $BlackthornInstallPathError is protected by Windows."
    Abort
  ${endif}
FunctionEnd
