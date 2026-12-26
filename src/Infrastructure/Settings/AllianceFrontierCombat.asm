; The caller already supplies the candidate list and the four formation arguments.
; Forward the checked command object as the seventh argument.
EXTERN FrontierSortAttack:PROC
EXTERN FrontierSortSiege:PROC

.code

Attack MACRO labelName, context
PUBLIC labelName
labelName PROC
    mov r10, context
    mov eax, DWORD PTR [rsp+28h]
    mov r11d, DWORD PTR [rsp+30h]
    sub rsp, 38h
    mov DWORD PTR [rsp+20h], eax
    mov DWORD PTR [rsp+28h], r11d
    mov QWORD PTR [rsp+30h], r10
    call FrontierSortAttack
    add rsp, 38h
    ret
labelName ENDP
ENDM

Attack FrontierAttack22, QWORD PTR [rsp+80h]
Attack FrontierAttack8, QWORD PTR [rsp+60h]
Attack FrontierAttack9, QWORD PTR [rsp+50h]
Attack FrontierAttack10, QWORD PTR [rbp-80h]

PUBLIC FrontierAttack11
FrontierAttack11 PROC
    mov r9, QWORD PTR [rsp+78h]
    jmp FrontierSortSiege
FrontierAttack11 ENDP

END
