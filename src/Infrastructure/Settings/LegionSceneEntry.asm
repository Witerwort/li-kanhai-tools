option casemap:none

EXTERN LegionSceneLaunchTask:PROC
EXTERN LegionSceneConfirmLoad:PROC
EXTERN LegionSceneAdvanceClock:PROC
EXTERN LegionSceneSettleTurn:PROC
EXTERN LegionSceneFinalizeTurn:PROC
PUBLIC LegionSceneLaunchSite
PUBLIC LegionSceneConfirmSite
PUBLIC LegionSceneClockSite
PUBLIC LegionSceneTurnSite
PUBLIC LegionSceneFinalizeSite

.code
LegionSceneLaunchSite PROC
    mov rdx, rdi
    jmp LegionSceneLaunchTask
LegionSceneLaunchSite ENDP

LegionSceneConfirmSite PROC
    mov rcx, rbx
    jmp LegionSceneConfirmLoad
LegionSceneConfirmSite ENDP

LegionSceneClockSite PROC
    mov rcx, rbx
    jmp LegionSceneAdvanceClock
LegionSceneClockSite ENDP

LegionSceneTurnSite PROC
    mov rdx, rbx
    jmp LegionSceneSettleTurn
LegionSceneTurnSite ENDP

LegionSceneFinalizeSite PROC
    mov rdx, rbx
    jmp LegionSceneFinalizeTurn
LegionSceneFinalizeSite ENDP
END
