package libhermes

import (
	"math"
	"slices"
	"testing"

	"go.mau.fi/whatsmeow"

	"go.mau.fi/mautrix-meta/pkg/messagix/socket"
	"go.mau.fi/mautrix-meta/pkg/messagix/table"
)

func TestFacebookSendMentions(t *testing.T) {
	const text = "🙂 @Everyone and @Alex"
	want := []apiMention{
		{Offset: 3, Length: 9},
		{Offset: 17, Length: 5, UserID: "456"},
	}
	supplied := append(slices.Clone(want), apiMention{Offset: 17, Length: 5, UserID: "invalid"})
	got, data := facebookSendMentions(text, supplied, &threadRow{Type: table.GROUP_THREAD}, 123)
	if !slices.Equal(got, want) {
		t.Fatalf("local mentions = %+v; want %+v", got, want)
	}
	wantData := socket.MentionData{
		MentionIDs: "123,456", MentionOffsets: "3,17", MentionLengths: "9,5", MentionTypes: "t,p",
	}
	if data == nil || *data != wantData {
		t.Fatalf("LightSpeed metadata = %+v; want %+v", data, wantData)
	}
	if echoed := parseMentions(data.MentionIDs, data.MentionOffsets, data.MentionLengths, data.MentionTypes); !slices.Equal(echoed, want) {
		t.Errorf("server echo mentions = %+v; want %+v", echoed, want)
	}
}

func TestFacebookSendMentionsRejectsInvalidEveryone(t *testing.T) {
	const text = "🙂@everyone"
	mention := apiMention{Offset: 2, Length: 9}
	for _, test := range []struct {
		name       string
		threadType table.ThreadType
		folder     string
		threadKey  int64
		tag        apiMention
	}{
		{"direct chat", table.ONE_TO_ONE, folderInbox, 123, mention},
		{"encrypted group on plain transport", table.ENCRYPTED_OVER_WA_GROUP, folderInbox, 123, mention},
		{"marketplace", table.MARKETPLACE, folderInbox, 123, mention},
		{"group request", table.GROUP_THREAD, folderRequests, 123, mention},
		{"spam group", table.GROUP_THREAD, folderFilteredRequests, 123, mention},
		{"missing destination", table.GROUP_THREAD, folderInbox, 0, mention},
		{"negative destination", table.GROUP_THREAD, folderInbox, -1, mention},
		{"negative offset", table.GROUP_THREAD, folderInbox, 123, apiMention{Offset: -1, Length: 9}},
		{"inside surrogate pair", table.GROUP_THREAD, folderInbox, 123, apiMention{Offset: 1, Length: 9}},
		{"too far", table.GROUP_THREAD, folderInbox, 123, apiMention{Offset: math.MaxInt, Length: 9}},
		{"wrong length", table.GROUP_THREAD, folderInbox, 123, apiMention{Offset: 2, Length: 8}},
	} {
		t.Run(test.name, func(t *testing.T) {
			thread := &threadRow{Type: test.threadType, Folder: test.folder}
			got, data := facebookSendMentions(text, []apiMention{test.tag}, thread, test.threadKey)
			if len(got) != 0 || data != nil {
				t.Errorf("invalid @everyone gave local mentions %+v and wire data %+v", got, data)
			}
		})
	}
}

func TestMarkVoice(t *testing.T) {
	audio := func() *mediaFile { return &mediaFile{kind: kindAudio, mimeType: "audio/mp4"} }
	voice := &apiVoice{DurationMs: 4200}

	files := []*mediaFile{audio()}
	if err := markVoice(files, voice); err != nil || files[0].voice != voice {
		t.Fatalf("one recorded audio file: err %v, voice %v", err, files[0].voice)
	}
	if err := markVoice([]*mediaFile{audio()}, nil); err != nil {
		t.Fatalf("no voice: %v", err)
	}
	for name, bad := range map[string][]*mediaFile{
		"two files": {audio(), audio()},
		"a picture": {{kind: kindImage, mimeType: "image/jpeg"}},
	} {
		if err := markVoice(bad, voice); err == nil {
			t.Errorf("%s was accepted as a voice message", name)
		}
	}
	if err := markVoice([]*mediaFile{audio()}, &apiVoice{}); err == nil {
		t.Error("a voice message without its length was accepted")
	}
	recorded := []*mediaFile{{path: `C:\x\Voice message.M4A`, kind: kindFile, mimeType: "audio/x-m4a"}}
	if err := markVoice(recorded, voice); err != nil || recorded[0].mimeType != "audio/mp4" {
		t.Errorf("a recorded .m4a: err %v, mimetype %q (want audio/mp4)", err, recorded[0].mimeType)
	}
}

func TestVoiceMessageContent(t *testing.T) {
	f := &mediaFile{kind: kindAudio, mimeType: "audio/mp4", filename: "voice.m4a", data: []byte{1, 2, 3}, voice: &apiVoice{DurationMs: 4200}}
	content, err := e2eeMediaContent(f, whatsmeow.MediaAudio, whatsmeow.UploadResponse{})
	if err != nil {
		t.Fatal(err)
	}
	audio := content.GetAudioMessage()
	if audio == nil || !audio.GetPTT() {
		t.Fatalf("not a voice message: %+v", content)
	}
	transport, err := audio.Decode()
	if err != nil {
		t.Fatal(err)
	}
	if got := transport.GetAncillary().GetSeconds(); got != 5 {
		t.Errorf("seconds = %d, want 5 (4.2 s rounded up)", got)
	}
	if got := transport.GetIntegral().GetTransport().GetAncillary().GetMimetype(); got != "audio/mp4" {
		t.Errorf("mimetype = %q", got)
	}

	f.voice = nil
	if _, err := e2eeMediaContent(f, whatsmeow.MediaAudio, whatsmeow.UploadResponse{}); err == nil {
		t.Error("an audio file that isn't a voice message was sent as audio")
	}
}

func TestVoiceSeconds(t *testing.T) {
	for ms, want := range map[int]uint32{300: 1, 1000: 1, 1001: 2, 59_500: 60} {
		if got := voiceSeconds(ms); got != want {
			t.Errorf("voiceSeconds(%d) = %d, want %d", ms, got, want)
		}
	}
}

func TestExtensionForVoiceMessages(t *testing.T) {
	for _, mimeType := range []string{"audio/opus", "audio/ogg", "audio/ogg; codecs=opus"} {
		if got := extensionFor(mimeType); got != ".ogg" {
			t.Errorf("extensionFor(%q) = %q, want .ogg", mimeType, got)
		}
	}
}
