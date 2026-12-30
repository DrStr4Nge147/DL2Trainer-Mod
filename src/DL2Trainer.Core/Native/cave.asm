; Code that runs inside the game. Everything the code needs from outside is read from the header,
; so the block can be placed at any address. Offsets below are mirrored in Cave.cs.
; Rebuild cave.bin with tools\build-cave.ps1 after a change.

_TEXT SEGMENT ALIGN(16) 'CODE'
base LABEL BYTE
player_ptr     dq 0          ; 00  address of the pointer to the player
fn_entity      dq 0          ; 08  engine function that builds an empty entity reference
fn_move        dq 0          ; 10  game function that moves the player to a matrix
fn_ray         dq 0          ; 18  engine ray test
ret_frame      dq 0          ; 20  where frame_hook returns to
fn_give        dq 0          ; 28  game function that gives an item
ret_bought     dq 0          ; 30  where bought_hook returns to
free_site      dq 0          ; 38  first byte is 0Fh while free blueprint upgrades is on
levels         dq 0          ; 40  blueprint level list
fn_clock       dq 0          ; 48  the real QueryPerformanceCounter
speed          dq 3FF0000000000000h ; 50  double, 1.0
fraction       dq 0          ; 58
last_real      dq 0          ; 60
last_shown     dq 0          ; 68
clock_lock     dd 0          ; 70
               dd 0
magic          db 'DL2TRNR5' ; 78
matrix         dq 6 dup(0)   ; 80
entity         dq 2 dup(0)   ; B0
none1          dq 8 dup(0)   ; C0
none2          dq 8 dup(0)   ; 100
no_name        dq 0          ; 140
move_flag      dd 0          ; 148
               dd 0
none3          dq 2 dup(0)   ; 150
ray_state      dd 0          ; 160  0 idle, 1 requested, 2 finished
ray_hit        dd 0          ; 164
ray_kind       dd 1          ; 168
               dd 0
ray_from       dd 3 dup(0)   ; 170
ray_to         dd 3 dup(0)   ; 17C  replaced by the hit point
off_frame      dd frame_hook - base  ; 188
off_bought     dd bought_hook - base ; 18C
off_give       dd give_hook - base   ; 190
off_clock      dd clock_hook - base  ; 194
give_state     dd 0          ; 198  0 idle, 1 requested, 2 finished
give_left      dd 0          ; 19C  still to be added
give_added     dd 0          ; 1A0
give_failed    dd 0          ; 1A4  0 ok, 1 did not fit, 2 the game refused the item
give_blueprint dd 0          ; 1A8
give_place     dd 0          ; 1AC  where the last one was added: 0 backpack, 3 temporary items
give_definition dq 0         ; 1B0
fn_desc_init   dq 0          ; 1B8  builds an empty item description
fn_desc_fill   dq 0          ; 1C0  fills it from a definition
fn_desc_valid  dq 0          ; 1C8
fn_set_count   dq 0          ; 1D0
fn_desc_free   dq 0          ; 1D8
fn_loaded_ammo dq 0          ; 1E0  whether an item category is loaded ammo
fn_menu        dq 0          ; 1E8  the game's handler of inventory menu messages
owner_ptr      dq 0          ; 1F0  address of the pointer to the player that owns the inventory
remove_player  dq 0          ; 1F8  what the request was made for; all of it must still be so
remove_group   dq 0          ; 200
remove_list    dq 0          ; 208
remove_item    dq 0          ; 210
remove_def     dq 0          ; 218
remove_serial  dq 0          ; 220
remove_until   dq 0          ; 228  clock value after which the request no longer counts
remove_type    dq 0          ; 230  class of an item
remove_where   dd 0          ; 238  0 backpack, 1 storage
remove_count   dd 0          ; 23C
remove_seed    dd 0          ; 240
remove_request dd 0          ; 244  number of the waiting request, 0 none
remove_cancel  dd 0          ; 248  number of the last cancelled request
remove_done    dd 0          ; 24C  number of the last finished request
remove_result  dd 0          ; 250  0 called, 1 too late, 2 save changed, 3 list in use, 4 not there, 5 item changed
remove_amount  dd 0          ; 254  what the game says it removed
off_menu       dd menu_hook - base   ; 258

ALIGN 16
; Once per frame on the game thread, at the end of the day cycle update.
frame_hook:
  cmp dword ptr [move_flag],0
  je moved
  mov dword ptr [move_flag],0
  sub rsp,40h
  mov rax,[player_ptr]
  cmp qword ptr [rax],0
  je no_player
  xor edx,edx
  lea rcx,[entity]
  call qword ptr [fn_entity]
  lea rax,[none1]
  mov [rsp+20h],rax
  lea rax,[none2]
  mov [rsp+28h],rax
  lea rax,[no_name]
  mov [rsp+30h],rax
  lea r9,[entity]
  mov r8d,1
  lea rdx,[matrix]
  mov rax,[player_ptr]
  mov rcx,[rax]
  call qword ptr [fn_move]
no_player:
  add rsp,40h
moved:
  cmp dword ptr [ray_state],1
  jne ray_skip
  mov dword ptr [ray_hit],0
  sub rsp,70h
  mov rax,[player_ptr]
  mov rax,[rax]
  test rax,rax
  je ray_done
  cmp qword ptr [rax+40h],0
  je ray_done
  lea rcx,[rax+20h]
  lea r10,[rax+10h]
  mov [rsp+38h],r10
  lea rax,[ray_to]
  mov [rsp+20h],rax
  lea rax,[none3]
  mov [rsp+58h],rax
  xor eax,eax
  mov [rsp+28h],rax
  mov [rsp+30h],rax
  mov [rsp+40h],rax
  mov [rsp+48h],rax
  mov [rsp+50h],rax
  lea r9,[ray_from]
  xor r8d,r8d
  mov edx,[ray_kind]
  call qword ptr [fn_ray]
  movzx eax,al
  mov [ray_hit],eax
ray_done:
  add rsp,70h
  mov dword ptr [ray_state],2
ray_skip:
  ; Adds one stack or one copy of an item per frame.
  cmp dword ptr [give_state],1
  jne frame_done
  mov rax,[player_ptr]
  mov rax,[rax]
  test rax,rax
  je frame_done
  cmp qword ptr [rax+470h],0
  je frame_done
  ; 00-37 outgoing arguments, 40 count, 48 result, 50-1DF item description,
  ; 1E0 lists with a limit, 1E8-1F3 their limits
  sub rsp,200h
  cmp dword ptr [give_blueprint],0
  je give_item
  mov rcx,rax
  mov rdx,[give_definition]
  xor r8d,r8d
  xor r9d,r9d
  mov qword ptr [rsp+20h],0
  call qword ptr [fn_give]
  mov dword ptr [give_added],1
  mov dword ptr [give_left],0
  jmp give_finished
give_item:
  lea rcx,[rsp+50h]
  call qword ptr [fn_desc_init]
  xor ecx,ecx
  mov rdx,[give_definition]
  lea r8,[rsp+50h]
  xor r9d,r9d
  mov qword ptr [rsp+20h],0
  mov qword ptr [rsp+28h],0   ; seed, 0 = random
  mov qword ptr [rsp+30h],-1  ; the definition's own quality
  call qword ptr [fn_desc_fill]
  test al,al
  je give_refused
  lea rcx,[rsp+50h]
  call qword ptr [fn_desc_valid]
  test al,al
  je give_refused
  mov rcx,[give_definition]
  mov rax,[rcx]
  call qword ptr [rax+2A8h]   ; category
  mov ecx,eax
  call qword ptr [fn_loaded_ammo]
  mov dword ptr [rsp+40h],1
  test al,al
  jne give_add                ; its count must stay as filled
  mov rcx,[give_definition]
  mov rax,[rcx]
  call qword ptr [rax+818h]   ; largest stack
  mov edx,1
  cmp eax,edx
  cmovl eax,edx
  mov edx,[give_left]
  cmp edx,eax
  cmovg edx,eax
  mov [rsp+40h],edx
  lea rcx,[rsp+50h]
  call qword ptr [fn_set_count]
give_add:
  ; Some fights put the backpack away and give the player temporary items. The game then adds
  ; to those instead, so choose the place the way the game does.
  mov rax,[player_ptr]
  mov rcx,[rax]
  add rcx,468h                ; the player's inventory
  mov rax,[rcx]
  call qword ptr [rax+0E0h]   ; whether the temporary items are in use
  neg al
  sbb eax,eax
  and eax,3
  mov [give_place],eax
  mov [rsp+28h],rax
  ; The lists of consumables, throwables and weapons take no new stack once they are full.
  ; Let them hold as many as the game can count while this one is added.
  mov ecx,eax
  mov rax,[player_ptr]
  mov rax,[rax]
  mov rax,[rax+rcx*8+470h]
  xor edx,edx
  test rax,rax
  je limits_known
  mov rdx,[rax+58h]
limits_known:
  mov [rsp+1E0h],rdx
  test rdx,rdx
  je limits_raised
  xor ecx,ecx
raise_limit:
  mov rax,[rdx+rcx*8+40h]
  test rax,rax
  je raise_next
  mov r8d,[rax+48h]
  mov [rsp+rcx*4+1E8h],r8d
  cmp r8d,500
  jge raise_next
  mov dword ptr [rax+48h],500
raise_next:
  inc ecx
  cmp ecx,3
  jb raise_limit
limits_raised:
  mov rax,[player_ptr]
  mov rcx,[rax]
  add rcx,468h
  lea rdx,[rsp+50h]
  xor r8d,r8d
  xor r9d,r9d
  mov qword ptr [rsp+20h],0
  mov qword ptr [rsp+30h],0
  mov rax,[rcx]
  call qword ptr [rax+68h]
  mov [rsp+48h],rax
  mov rdx,[rsp+1E0h]
  test rdx,rdx
  je limits_restored
  xor ecx,ecx
restore_limit:
  mov rax,[rdx+rcx*8+40h]
  test rax,rax
  je restore_next
  mov r8d,[rsp+rcx*4+1E8h]
  mov [rax+48h],r8d
restore_next:
  inc ecx
  cmp ecx,3
  jb restore_limit
limits_restored:
  lea rcx,[rsp+50h]
  call qword ptr [fn_desc_free]
  cmp qword ptr [rsp+48h],0
  je give_full
  mov eax,[rsp+40h]
  add [give_added],eax
  sub [give_left],eax
  jg give_out                 ; the rest follows in later frames
  jmp give_finished
give_full:
  mov dword ptr [give_failed],1
  jmp give_finished
give_refused:
  lea rcx,[rsp+50h]
  call qword ptr [fn_desc_free]
  mov dword ptr [give_failed],2
give_finished:
  mov dword ptr [give_state],2 ; last, so the other fields are complete
give_out:
  add rsp,200h
frame_done:
  mov eax,[rbx+10h]
  movaps xmm6,xmmword ptr [rsp+40h]
  jmp qword ptr [ret_frame]

; A shop purchase succeeded. r13 = player, rsi+30h = the item that was bought.
bought_hook:
  mov rcx,r13
  lea rdx,[rsi+30h]
  mov r8d,1
  call chain
  mov rbx,[rbp+1B8h]
  jmp qword ptr [ret_bought]

; Replaces the call that gives a weapon blueprint level. rcx = player, rdx = the level.
give_hook:
  sub rsp,38h
  mov [rsp+28h],rcx
  mov [rsp+30h],rdx
  mov dword ptr [rsp+20h],0
  call qword ptr [fn_give]
  mov rcx,[rsp+28h]
  mov rdx,[rsp+30h]
  xor r8d,r8d
  call chain
  add rsp,38h
  ret

; Gives every remaining level of a blueprint. rcx = player, rdx = level just received,
; r8d = 1 to continue only if the level below was already owned.
chain:
  push rbx
  push rsi
  push rdi
  push r12
  sub rsp,38h
  mov rdi,rcx
  mov r12d,r8d
  mov rax,[free_site]
  cmp byte ptr [rax],0Fh
  jne chain_done
  mov rcx,rdx
  mov rax,[rdx]
  call qword ptr [rax+298h]
  mov eax,[rax]
  call find
  test rbx,rbx
  je chain_done
  mov esi,20
  test r12d,r12d
  je next_level
  mov rdx,[rbx+10h]
  test rdx,rdx
  je next_level
  call owned
  test al,al
  je chain_done
next_level:
  mov rdx,[rbx+8]
  call owned
  test al,al
  jne have_level
  mov rcx,rdi
  mov rdx,[rbx+8]
  xor r8d,r8d
  xor r9d,r9d
  mov dword ptr [rsp+20h],0
  call qword ptr [fn_give]
have_level:
  mov rax,[rbx+8]
  mov eax,[rax+40h]
  call find
  test rbx,rbx
  je chain_done
  dec esi
  jne next_level
chain_done:
  add rsp,38h
  pop r12
  pop rdi
  pop rsi
  pop rbx
  ret

; rdi = player, rdx = blueprint level. Returns al = 1 if the player has it.
owned:
  sub rsp,28h
  mov rax,[rdi+490h]
  mov rax,[rax+30h]
  lea rcx,[rdi+490h]
  add rdx,40h
  call rax
  add rsp,28h
  ret

; eax = item id. Returns rbx = its row in the level list, or 0. Rows: id, next level, level below, unused.
find:
  mov rbx,[levels]
  test rbx,rbx
  je not_found
look:
  cmp qword ptr [rbx+8],0
  je not_found
  cmp [rbx],eax
  je found
  add rbx,20h
  jmp look
not_found:
  xor ebx,ebx
found:
  ret

; Stands in for QueryPerformanceCounter and lets time run faster or slower without ever going back.
clock_hook:
  push rbx
  sub rsp,30h
  mov rbx,rcx
  lea rcx,[rsp+28h]
  call qword ptr [fn_clock]
take_lock:
  mov eax,1
  xchg [clock_lock],eax
  test eax,eax
  je locked
  pause
  jmp take_lock
locked:
  mov rdx,[rsp+28h]
  mov rax,rdx
  sub rax,[last_real]
  jle clock_same
  mov [last_real],rdx
  cvtsi2sd xmm0,rax
  mulsd xmm0,qword ptr [speed]
  addsd xmm0,qword ptr [fraction]
  cvttsd2si rax,xmm0
  cvtsi2sd xmm1,rax
  subsd xmm0,xmm1
  movsd qword ptr [fraction],xmm0
  add [last_shown],rax
clock_same:
  mov rax,[last_shown]
  mov dword ptr [clock_lock],0
  mov [rbx],rax
  mov eax,1
  add rsp,30h
  pop rbx
  ret

; In front of the inventory menu's message handler, where the game removes items itself.
; Removes one whole stack, once per request. The handler runs on changing threads.
menu_hook:
  cmp dword ptr [remove_request],0
  jne remove_start
  jmp qword ptr [fn_menu]
remove_start:
  push rbx
  push rsi
  push rdi
  sub rsp,90h                 ; 00-27 outgoing arguments, 28 clock, 30-4F and 50-8F the handler's arguments
  mov [rsp+30h],rcx
  mov [rsp+38h],rdx
  mov [rsp+40h],r8
  mov [rsp+48h],r9
  movaps [rsp+50h],xmm0
  movaps [rsp+60h],xmm1
  movaps [rsp+70h],xmm2
  movaps [rsp+80h],xmm3
  ; Take the request, so that no other thread can carry it out too.
  mov eax,[remove_request]
  test eax,eax
  je remove_out
  xor ecx,ecx
  lock cmpxchg dword ptr [remove_request],ecx
  jne remove_out
  mov esi,eax
  mov dword ptr [remove_amount],0
  mov ebx,1
  cmp [remove_cancel],esi
  je remove_finished
  mov qword ptr [rsp+28h],0
  lea rcx,[rsp+28h]
  call qword ptr [fn_clock]
  mov rax,[rsp+28h]
  cmp rax,[remove_until]
  jg remove_finished
  inc ebx                     ; 2: the same player with the same inventory
  mov rax,[owner_ptr]
  mov rdi,[rax]
  test rdi,rdi
  je remove_finished
  cmp rdi,[remove_player]
  jne remove_finished
  mov eax,[remove_where]
  mov rdx,[rdi+rax*8+470h]
  cmp rdx,[remove_group]
  jne remove_finished
  inc ebx                     ; 3: nobody is being told about a change of this list
  mov rdx,[remove_list]
  cmp byte ptr [rdx+30h],0
  jne remove_finished
  inc ebx                     ; 4: the item is still in the list
  mov r8,[rdx+38h]
  mov r9,r8
  shr r9,56
  dec r9d
  jns remove_counted          ; a short list has its length + 1 in the top byte
  mov r9d,[rdx+40h]
remove_counted:
  cmp r9d,5000                ; no list is this long
  ja remove_finished
  shl r8,16
  shr r8,16
  mov r10,[remove_item]
remove_look:
  dec r9d
  js remove_finished
  mov rax,[r8]
  add r8,8
  shl rax,16
  shr rax,16
  cmp rax,r10
  jne remove_look
  inc ebx                     ; 5: and it is still the same
  mov rax,[remove_type]
  cmp [r10],rax
  jne remove_finished
  mov rax,[r10+48h]
  shl rax,16
  shr rax,16
  cmp rax,[remove_def]
  jne remove_finished
  mov rax,[remove_serial]
  cmp [r10+1A8h],rax
  jne remove_finished
  mov eax,[remove_seed]
  cmp [r10+50h],eax
  jne remove_finished
  mov eax,[remove_count]
  cmp [r10+10h],eax
  jne remove_finished
  xor ebx,ebx
  lea rcx,[rdi+468h]          ; the player's inventory
  mov rdx,r10
  mov r8d,-1                  ; the whole stack
  mov r9d,15                  ; the reason the game gives when it clears an entry away
  mov eax,[remove_where]
  mov [rsp+20h],rax
  mov rax,[rcx]
  call qword ptr [rax+80h]
  mov [remove_amount],eax
remove_finished:
  mov [remove_result],ebx
  mov [remove_done],esi       ; last, so the other fields are complete
remove_out:
  mov rcx,[rsp+30h]
  mov rdx,[rsp+38h]
  mov r8,[rsp+40h]
  mov r9,[rsp+48h]
  movaps xmm0,[rsp+50h]
  movaps xmm1,[rsp+60h]
  movaps xmm2,[rsp+70h]
  movaps xmm3,[rsp+80h]
  add rsp,90h
  pop rdi
  pop rsi
  pop rbx
  jmp qword ptr [fn_menu]
_TEXT ENDS
END
