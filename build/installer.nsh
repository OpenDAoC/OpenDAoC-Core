!include FileFunc.nsh
!include LogicLib.nsh
!include nsDialogs.nsh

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
Var BlackthornMigrationRoot
Var BlackthornMigrationPath

; Versions up to v0.26.2 could be installed directly into C:\Blackthorn. Their
; standard update uninstaller recursively removes its entire $INSTDIR. Move
; only the registered install location to the new launcher subdirectory before
; the normal upgrade sequence invokes that old uninstaller. The old uninstaller
; will then clean the empty/new launcher directory rather than the game root.
!macro blackthornMigrateRootInstall root
  ReadRegStr $0 ${root} "${INSTALL_REGISTRY_KEY}" InstallLocation
  StrCmp "$0" "$BlackthornMigrationRoot" 0 +2
    WriteRegStr ${root} "${INSTALL_REGISTRY_KEY}" InstallLocation "$BlackthornMigrationPath"
!macroend

!macro preInit
  ${GetRoot} "$WINDIR" $BlackthornMigrationRoot
  StrCpy $BlackthornMigrationRoot "$BlackthornMigrationRoot\Blackthorn"
  StrCpy $BlackthornMigrationPath "$BlackthornMigrationRoot\Blackthorn Launcher"
  !insertmacro blackthornMigrateRootInstall HKLM
  !insertmacro blackthornMigrateRootInstall HKCU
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
