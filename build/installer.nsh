!macro customInit
  ; Use the shared Blackthorn location for fresh installs while preserving
  ; the registered location when upgrading an existing installation.
  ${if} $perUserInstallationFolder == ""
    ${if} $perMachineInstallationFolder == ""
      StrCpy $INSTDIR "C:\Blackthorn\launcher"
    ${endif}
  ${endif}
!macroend
