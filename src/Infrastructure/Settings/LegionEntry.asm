option casemap:none
EXTERN LegionEntryRead:PROC
EXTERN __ImageBase:BYTE
PUBLIC LegionReadLate
PUBLIC LegionPayloadConfigAddress

.code
LegionReadLate PROC
    mov rdx, rbx
    jmp LegionEntryRead
LegionReadLate ENDP

; The PE installer maps this writable area independently from the linked .text.
LegionPayloadConfigAddress PROC
    lea rax, [__ImageBase + 101000h]
    ret
LegionPayloadConfigAddress ENDP
END
