// gcc panref.c -lxmp -o panref
#include "xmp.h"
#include <stdio.h>
int main(int n,char**a){ xmp_context c=xmp_create_context(); if(xmp_load_module(c,a[1]))return 1; xmp_start_player(c,48000,0); struct xmp_frame_info f; struct xmp_module_info mi; xmp_get_module_info(c,&mi); int row=-1,lr=-1,lp=-1; while(!xmp_play_frame(c)){ xmp_get_frame_info(c,&f); if(f.loop_count)break; if(f.frame==0) row++; for(int k=0;k<mi.mod->chn;k++) printf("%d %d %d %d %d\n",k+1,row,f.frame,f.channel_info[k].pan,f.channel_info[k].volume); } }
