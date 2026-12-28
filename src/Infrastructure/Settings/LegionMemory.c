#include <stddef.h>
#include <string.h>

/* Native payload has no C runtime import. Compilers may lower structure copies
   and local zeroing to these three functions even when source does not call them. */
void *memcpy(void *target, const void *source, size_t size)
{
    volatile unsigned char *out = target;
    const volatile unsigned char *in = source;
    for (size_t i = 0; i < size; ++i) out[i] = in[i];
    return target;
}

void *memset(void *target, int value, size_t size)
{
    volatile unsigned char *out = target;
    for (size_t i = 0; i < size; ++i) out[i] = (unsigned char)value;
    return target;
}

int memcmp(const void *left, const void *right, size_t size)
{
    const volatile unsigned char *a = left;
    const volatile unsigned char *b = right;
    for (size_t i = 0; i < size; ++i)
        if (a[i] != b[i]) return (int)a[i] - (int)b[i];
    return 0;
}
