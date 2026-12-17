// Host simulation of first use, interrupted updates, and ordinary restarts.
#define EXPAND_TEST
#include "../src/expand.c"
#include <stdio.h>
#include <assert.h>
static uint32_t file[112*1024/4];
static uint8_t raw[MAX_OUTPUT];
int main(int argc,char **argv)
{
    assert(argc==4);
    FILE *f=fopen(argv[1],"rb");
    assert(f);
    size_t skip=fread(file,1,sizeof(file),f);
    fclose(f);
    f=fopen(argv[2],"rb");
    assert(f);
    size_t size=fread(raw,1,sizeof(raw),f);
    fclose(f);
    f=fopen(argv[3],"rb");
    assert(f);
    size_t total=fread(file,1,sizeof(file),f);
    fclose(f);
    assert(skip%4==0 && skip<total && size>PAGE*4);
    Image *im=(Image *)(file+skip/4);
    unsigned avail=total-skip;
    assert(!expand(im,avail/2) && !writes);
    im->data[5]^=1;
    assert(!expand(im,avail) && !writes);
    im->data[5]^=1;
    fail_at=4;
    assert(!expand(im,avail) && writes==4);
    assert(expand(im,avail) && !memcmp(DEST,raw,size));
    unsigned saved=writes;
    assert(expand(im,avail) && saved==writes);
    test_flash[987]^=1;
    assert(expand(im,avail) && writes==saved+1 && !memcmp(DEST,raw,size));
    puts("PASS: C decoder, interrupted update, CRC, idempotent restart and single-page repair");
}
