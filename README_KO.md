# ArenaRelay · Godot 4 AOS 프로젝트용

## Claude에 전달할 작업 요청
기존 Godot 프로젝트를 먼저 살펴보고 게임 로직과 씬을 유지해 주세요. ArenaNet.gd를 Autoload로 등록하고 기존 멀티플레이 메뉴에 방 생성, 자동 목록, 선택 입장, 퇴장, 방장 시작을 연결해 주세요. 초대 코드 입력창은 필요 없습니다. 기존 게임의 입력 처리, 캐릭터 생성, 좌표계, 체력과 애니메이션을 아래 신호에 매핑하세요. 기존 ENet/RPC가 있다면 중복 실행하지 말고 연동 방식을 먼저 확인하세요. 한 경기에 2~10명, 팀마다 최대 5명입니다. 실제 게임에서 쓰는 스킬, 미니언, 타워, 오브젝트, 사망 및 부활 등은 기존 데이터 구조를 확인한 후 필요한 메시지를 서버와 클라이언트 양쪽에 명시적으로 추가하세요. 같은 PC 두 인스턴스로 먼저 검증하고 변경한 파일을 알려 주세요.

## 실행
1. 서버 개발용 PC에 .NET 10 SDK를 설치한 뒤 RunLocal.cmd를 실행합니다. 기본 주소는 http://127.0.0.1:3100 입니다. 웹페이지에는 상태 문구만 표시됩니다.
2. Godot 프로젝트에는 ArenaNet.gd만 복사합니다. 프로젝트 설정의 자동 로드에 ArenaNet 이름으로 추가하세요. UI와 플레이 씬은 포함하지 않았습니다.
3. 클라우드 시연은 허용된 환경에서 진행하세요. 이 폴더 내용을 Git 저장소 루트에 두고 Render에서 New > Blueprint로 render.yaml을 불러오세요. 또는 Web Service에서 Docker, Free를 선택하세요. 한 인스턴스만 사용합니다. 요금제와 사용량 한도를 확인한 후 배포하세요. https://render.com/docs/free
4. 배포 후 양쪽의 ArenaNet.base_url에 동일한 HTTPS 서비스 주소를 설정합니다. 방별 주소를 입력할 필요가 없습니다. 무료 인스턴스가 절전 중이면 첫 목록 조회가 지연될 수 있습니다. 서버 재시작 시 방은 초기화됩니다.

## 메뉴 예시 (기존 Control에 적용, Rooms는 VBoxContainer)
    func _ready():
        ArenaNet.rooms_updated.connect(update_rooms)
        ArenaNet.browse()

    func update_rooms(rooms):
        for old in $Rooms.get_children():
            old.queue_free()
        for room in rooms:
            var button = Button.new()
            button.text = "%s  %d/10 %s" % [room.title, int(room.players), "잠금" if room.locked else ""]
            button.disabled = int(room.players) >= 10
            button.pressed.connect(enter.bind(room))
            $Rooms.add_child(button)

    func enter(room):
        ArenaNet.join_room(room, $Nickname.text, $Password.text if room.locked else "")

    func create():
        ArenaNet.create_room($Title.text, $Nickname.text, $Password.text)

목록 조회는 3초 간격이고 입장하면 중지됩니다. 메뉴 이탈 시 browse(false), 퇴장 후 leave()와 browse()를 사용하세요. 닉네임 1~14자, 방 제목 1~32자, 비밀번호는 빈칸 또는 6~48자입니다. 전용 임시 비밀번호를 사용하세요. 방 제목과 인원은 공개되며 잠금 방도 목록에 보입니다. code는 화면에 노출할 필요가 없는 내부 식별자입니다. 목록과 닉네임은 일반 텍스트로 표시하세요.

## 경기 연결
- roster_updated(players)로 대기실을 갱신합니다. 각 항목은 id, name, team입니다. 1번 방장, 홀수 A팀, 짝수 B팀입니다. 방장만 start_match()를 호출합니다. match_started 신호에서 기존 게임을 시작하세요.
- 참가자는 send_input(x,z,action,target_id)으로 목표 좌표, 동작 번호 0~15, 대상 0~10을 보냅니다. 방장은 input_received(player_id,command)로 받아 게임 규칙과 이동 가능 여부를 검사합니다. 방장 본인의 입력은 게임에 직접 적용하세요.
- 방장이 게임을 계산하고 send_state(rows)로 모든 플레이어를 한 번씩 포함한 배열을 보냅니다. 한 행은 [id,x,z,회전각,체력,동작번호]입니다. 예시 [[1,0,0,0,100,0],[2,10,0,0,100,0]]. 수신자는 state_received(rows)로 화면에 보간해 반영하세요. JSON의 ID는 int로 변환하세요. 2D는 z 대신 y를 사용합니다.
- 입력과 상태는 초당 10~20회 권장. 연결마다 초당 60건 초과 또는 한 건 8192바이트 초과 시 연결을 닫습니다. 서버가 연결을 기준으로 발신 ID를 지정합니다. 중앙 서버는 게임 승패나 치팅을 판정하지 않습니다.
- failed(reason)에서 full, denied, duplicate, title, invalid, started, list, connect 등을 표시하세요. 대기 중 방장이 나가거나 경기 중 한 명이라도 끊기면 방을 닫습니다. disconnected 신호에서 메뉴로 복귀하세요. 재접속은 아래 "추가된 기능"을 참고하세요. 방장 이전은 미구현입니다. 공개 서비스용 계정 인증과 부정행위 방지는 포함하지 않습니다.
- 서버 테스트는 서버가 꺼진 상태에서 dotnet build -c Release 후 Node.js 24로 node test.cjs를 실행합니다. 실제 WebSocket 클라이언트로 방 조회, 정원, 팀, 비밀번호, 상태 전파 등을 검사합니다. Godot 실행 및 클라우드 배포는 별도입니다.


## 추가된 기능 (PROJECT: LEGENDS 연동)
위에 적힌 기존 메시지와 규칙은 그대로 동작합니다. 새 기능은 방을 만들 때 keep=true 를 보낸 방에만 적용됩니다.
- **게임 자료(이진 메시지)**: 플레이어당 숫자 6개로는 미니언, 포탑, 스킬 효과, 상점을 담을 수 없어 추가했습니다. 한 메시지는 [받을 번호 1바이트][길이 4바이트][내용]의 반복이고, 받는 쪽에는 [보낸 번호][내용]으로 갑니다. 방장은 아무에게나, 참가자는 방장에게만 보낼 수 있습니다. 한 건 65536바이트, 초당 60건, 초당 1MB를 넘으면 연결을 닫습니다. 서버는 내용을 해석하지 않습니다.
- **끊김 유지와 재접속**: 경기 중 참가자가 끊겨도 방이 유지됩니다. {op:"rejoin", code, name, token}으로 같은 번호로 돌아옵니다. token 은 입장할 때 보낸 임의의 값입니다. 방장이 끊기면 방은 닫힙니다.
- **reopen / kick**: 방장이 경기 뒤 방을 다시 목록에 올리거나, 참가자를 내보냅니다.
- 혼자여도 시작할 수 있습니다(빈자리는 게임의 AI가 채움).
- 폰이 맵을 불러오는 동안 끊기지 않도록 응답 대기 시간을 15초에서 40초로 늘렸고, render.yaml 의 지역을 싱가포르로 정했습니다.
- node test.cjs 는 기존 검사와 추가 기능을 함께 확인합니다.
