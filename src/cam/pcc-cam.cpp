// The phone as a Windows camera: the media source Windows' camera service (FrameServer, LOCAL SERVICE) loads when a program opens
// "Phone webcam" (MFCreateVirtualCamera, src/Pcc/Devices/VirtualCamera.cs). It shows the 1280x720 NV12 frames that the user
// helper writes on \\.\pipe\pcc-camera, the last one again when none comes, black when the helper is not there.
// Build: installer\build-cam.ps1 (zig c++).
#include <initguid.h>
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mferror.h>
#include <ks.h>
#include <ksmedia.h>
#include <ksproxy.h>
#include <initializer_list>
#include <new>

static const UINT32 W = 1280, H = 720, SIZE_NV12 = W * H * 3 / 2;
static const wchar_t PIPE[] = L"\\\\.\\pipe\\pcc-camera";

// {7B6E5C0A-93D4-4E0B-9C31-2D8F41A6E5B7}, also in VirtualCamera.cs
static const GUID CLSID_PhoneCamera = {0x7b6e5c0a, 0x93d4, 0x4e0b, {0x9c, 0x31, 0x2d, 0x8f, 0x41, 0xa6, 0xe5, 0xb7}};

// Windows SDK definitions the mingw headers do not have
static const GUID STREAM_ID = {0x11bd5120, 0xd124, 0x446b, {0x88, 0xe6, 0x17, 0x06, 0x02, 0x57, 0xff, 0xf9}};                // MF_DEVICESTREAM_STREAM_ID
static const GUID STREAM_CATEGORY = {0x2939e7b8, 0xa62e, 0x4579, {0xb6, 0x74, 0xd4, 0x07, 0x3d, 0xfa, 0xbb, 0xba}};          // MF_DEVICESTREAM_STREAM_CATEGORY
static const GUID FRAMESERVER_SHARED = {0x1cb378e9, 0xb279, 0x41d4, {0xaf, 0x97, 0x34, 0xa2, 0x43, 0xe6, 0x83, 0x20}};       // MF_DEVICESTREAM_FRAMESERVER_SHARED
static const GUID FRAMESOURCE_TYPES = {0x17145fd1, 0x1b2b, 0x423c, {0x80, 0x01, 0x2b, 0x68, 0x33, 0xed, 0x35, 0x88}};        // MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES
static const GUID VIDEO_CAPTURE = {0xfb6c4281, 0x0353, 0x11d1, {0x90, 0x5f, 0x00, 0x00, 0xc0, 0xcc, 0x16, 0xba}};            // PINNAME_VIDEO_CAPTURE
static const GUID IID_KsControl = {0x28f54685, 0x06fd, 0x11d2, {0xb2, 0x7a, 0x00, 0xa0, 0xc9, 0x22, 0x31, 0x96}};            // IKsControl
static const GUID IID_MediaStream2 = {0xc5bc37d6, 0x75c7, 0x46a1, {0xa1, 0x32, 0x81, 0xb5, 0xf7, 0x23, 0xc2, 0x0f}};         // IMFMediaStream2
enum StreamState { StreamStopped, StreamPaused, StreamRunning }; // MF_STREAM_STATE
struct IMediaStream2 : public IMFMediaStream {
	virtual HRESULT STDMETHODCALLTYPE SetStreamState(StreamState) = 0;
	virtual HRESULT STDMETHODCALLTYPE GetStreamState(StreamState *) = 0;
};

static LONG g_objects;

#define TRY(x) do { HRESULT hr_ = (x); if (FAILED(hr_)) return hr_; } while (0)

struct Lock {
	SRWLOCK &l;
	explicit Lock(SRWLOCK &l) : l(l) { AcquireSRWLockExclusive(&l); }
	~Lock() { ReleaseSRWLockExclusive(&l); }
};

template <class T> struct Ptr {
	T *p = nullptr;
	~Ptr() { reset(); }
	void reset() { if (p) { p->Release(); p = nullptr; } }
	T **out() { reset(); return &p; }
	T *operator->() const { return p; }
	operator T *() const { return p; }
};

template <class T> static HRESULT give(T *from, T **to) {
	if (!to) return E_POINTER;
	from->AddRef();
	*to = from;
	return S_OK;
}

#define REFCOUNT                                                                             \
	LONG refs_ = 1;                                                                          \
	bool tryAddRef() {                                                                       \
		for (;;) {                                                                           \
			LONG cur = InterlockedCompareExchange(&refs_, 0, 0);                             \
			if (cur <= 0) return false;                                                      \
			if (InterlockedCompareExchange(&refs_, cur + 1, cur) == cur) return true;        \
		}                                                                                    \
	}                                                                                        \
	STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs_); }          \
	STDMETHODIMP_(ULONG) Release() override {                                                \
		ULONG n = InterlockedDecrement(&refs_);                                              \
		if (!n) delete this;                                                                 \
		return n;                                                                            \
	}

// The camera service asks every source for camera controls (zoom, exposure...): there are none.
#define NO_KS_CONTROLS                                                                       \
	STDMETHODIMP KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG *) override { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); } \
	STDMETHODIMP KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG *) override { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }     \
	STDMETHODIMP KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG *) override { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }

#define EVENTS(queue, lock)                                                                  \
	STDMETHODIMP BeginGetEvent(IMFAsyncCallback *cb, IUnknown *state) override { Ptr<IMFMediaEventQueue> q; TRY(events(q)); return q->BeginGetEvent(cb, state); } \
	STDMETHODIMP EndGetEvent(IMFAsyncResult *r, IMFMediaEvent **e) override { Ptr<IMFMediaEventQueue> q; TRY(events(q)); return q->EndGetEvent(r, e); }           \
	STDMETHODIMP GetEvent(DWORD flags, IMFMediaEvent **e) override { Ptr<IMFMediaEventQueue> q; TRY(events(q)); return q->GetEvent(flags, e); }                    \
	STDMETHODIMP QueueEvent(MediaEventType t, REFGUID ext, HRESULT hr, const PROPVARIANT *v) override { Ptr<IMFMediaEventQueue> q; TRY(events(q)); return q->QueueEventParamVar(t, ext, hr, v); } \
	HRESULT events(Ptr<IMFMediaEventQueue> &q) {                                             \
		Lock l(lock);                                                                        \
		if (!queue.p) return MF_E_SHUTDOWN;                                                  \
		q.p = queue.p;                                                                       \
		q.p->AddRef();                                                                       \
		return S_OK;                                                                         \
	}

static HRESULT makeType(IMFMediaType **out) {
	Ptr<IMFMediaType> t;
	TRY(MFCreateMediaType(t.out()));
	t->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
	t->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12);
	t->SetUINT64(MF_MT_FRAME_SIZE, ((UINT64)W << 32) | H);
	t->SetUINT64(MF_MT_FRAME_RATE, ((UINT64)30 << 32) | 1);
	t->SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, ((UINT64)1 << 32) | 1);
	t->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
	t->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE);
	t->SetUINT32(MF_MT_FIXED_SIZE_SAMPLES, TRUE);
	t->SetUINT32(MF_MT_SAMPLE_SIZE, SIZE_NV12);
	t->SetUINT32(MF_MT_DEFAULT_STRIDE, W);
	t->SetUINT32(MF_MT_AVG_BITRATE, SIZE_NV12 * 8 * 30);
	return give<IMFMediaType>(t.p, out);
}

class Source;

class Stream final : public IMediaStream2, public IKsControl {
	SRWLOCK lock_ = SRWLOCK_INIT; // short, never held while waiting
	Source *source_;              // weak: the source owns the stream and clears this in Shutdown
	Ptr<IMFMediaEventQueue> queue_;
	Ptr<IMFStreamDescriptor> desc_;
	Ptr<IMFAttributes> attrs_;
	StreamState state_ = StreamStopped;

	IUnknown *tokens_[32]; // sample requests not answered yet
	int first_ = 0, count_ = 0;

	SRWLOCK run_ = SRWLOCK_INIT; // starting and stopping the threads, one at a time
	bool shutdown_ = false;
	HANDLE reader_ = nullptr, sender_ = nullptr;
	HANDLE stop_, asked_, fresh_; // stop: manual reset; asked: a request is waiting; fresh: a new frame came

	SRWLOCK frameLock_ = SRWLOCK_INIT;
	BYTE *shown_ = nullptr, *next_ = nullptr;

public:
	REFCOUNT
	NO_KS_CONTROLS
	EVENTS(queue_, lock_)

	explicit Stream(Source *s) : source_(s) {
		InterlockedIncrement(&g_objects);
		stop_ = CreateEventW(nullptr, TRUE, FALSE, nullptr);
		asked_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
		fresh_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	}
	~Stream() {
		stop();
		CloseHandle(stop_); CloseHandle(asked_); CloseHandle(fresh_);
		InterlockedDecrement(&g_objects);
	}

	HRESULT init() {
		if (!stop_ || !asked_ || !fresh_) return E_OUTOFMEMORY;
		TRY(MFCreateEventQueue(queue_.out()));
		TRY(MFCreateAttributes(attrs_.out(), 4));
		Ptr<IMFMediaType> type;
		TRY(makeType(type.out()));
		IMFMediaType *types[] = {type};
		TRY(MFCreateStreamDescriptor(0, 1, types, desc_.out()));
		Ptr<IMFMediaTypeHandler> handler;
		TRY(desc_->GetMediaTypeHandler(handler.out()));
		TRY(handler->SetCurrentMediaType(type));
		IMFAttributes *both[] = {attrs_, desc_};
		for (IMFAttributes *a : both) {
			TRY(a->SetGUID(STREAM_CATEGORY, VIDEO_CAPTURE));
			TRY(a->SetUINT32(STREAM_ID, 0));
			TRY(a->SetUINT32(FRAMESERVER_SHARED, 1));
			TRY(a->SetUINT32(FRAMESOURCE_TYPES, 1)); // color
		}
		return S_OK;
	}

	IMFStreamDescriptor *descriptor() { return desc_; }
	IMFAttributes *attributes() { return attrs_; }

	HRESULT start() {
		{
			Lock l(run_);
			if (shutdown_) return MF_E_SHUTDOWN;
			if (!sender_) {
				if (!shown_) shown_ = new (std::nothrow) BYTE[SIZE_NV12];
				if (!next_) next_ = new (std::nothrow) BYTE[SIZE_NV12];
				if (!shown_ || !next_) return E_OUTOFMEMORY;
				black();
				ResetEvent(stop_);
				reader_ = CreateThread(nullptr, 0, [](void *p) -> DWORD { ((Stream *)p)->read(); return 0; }, this, 0, nullptr);
				sender_ = CreateThread(nullptr, 0, [](void *p) -> DWORD { ((Stream *)p)->deliver(); return 0; }, this, 0, nullptr);
				if (!reader_ || !sender_) { halt(); return E_OUTOFMEMORY; }
			}
		}
		{ Lock l(lock_); state_ = StreamRunning; }
		PROPVARIANT now;
		PropVariantInit(&now);
		now.vt = VT_I8;
		now.hVal.QuadPart = MFGetSystemTime();
		return QueueEvent(MEStreamStarted, GUID_NULL, S_OK, &now);
	}

	void stop() {
		{ Lock l(run_); halt(); }
		Lock l(lock_);
		state_ = StreamStopped;
		while (count_) if (IUnknown *t = pop()) t->Release();
	}

	void shutdown() {
		// Clear weak source pointer and queue before waiting on worker threads, preventing COM resurrection via GetMediaSource.
		{
			Lock l(lock_);
			source_ = nullptr;
			if (queue_.p) queue_->Shutdown();
			queue_.reset();
		}
		{
			Lock l(run_);
			shutdown_ = true;
			halt();
		}
		Lock l(lock_);
		state_ = StreamStopped;
		while (count_) if (IUnknown *t = pop()) t->Release();
	}

	STDMETHODIMP QueryInterface(REFIID id, void **out) override {
		if (!out) return E_POINTER;
		*out = nullptr;
		if (id == IID_IUnknown || id == IID_IMFMediaEventGenerator || id == IID_IMFMediaStream || id == IID_MediaStream2) *out = static_cast<IMediaStream2 *>(this);
		else if (id == IID_KsControl) *out = static_cast<IKsControl *>(this);
		else return E_NOINTERFACE;
		AddRef();
		return S_OK;
	}

	STDMETHODIMP GetMediaSource(IMFMediaSource **out) override;
	STDMETHODIMP GetStreamDescriptor(IMFStreamDescriptor **out) override {
		Lock l(lock_);
		return queue_.p ? give<IMFStreamDescriptor>(desc_, out) : MF_E_SHUTDOWN;
	}
	STDMETHODIMP RequestSample(IUnknown *token) override {
		Lock l(lock_);
		if (!queue_.p) return MF_E_SHUTDOWN;
		if (state_ != StreamRunning) return MF_E_INVALIDREQUEST;
		if (count_ == ARRAYSIZE(tokens_)) return MF_E_NOTACCEPTING;
		if (token) token->AddRef();
		tokens_[(first_ + count_++) % ARRAYSIZE(tokens_)] = token;
		SetEvent(asked_);
		return S_OK;
	}
	STDMETHODIMP SetStreamState(StreamState s) override {
		{ Lock l(lock_); if (!queue_.p) return MF_E_SHUTDOWN; if (state_ == s) return S_OK; }
		if (s == StreamRunning) return start();
		if (s == StreamStopped) { stop(); return QueueEvent(MEStreamStopped, GUID_NULL, S_OK, nullptr); }
		return MF_E_INVALID_STATE_TRANSITION;
	}
	STDMETHODIMP GetStreamState(StreamState *s) override {
		if (!s) return E_POINTER;
		Lock l(lock_);
		*s = state_;
		return queue_.p ? S_OK : MF_E_SHUTDOWN;
	}

private:
	IUnknown *pop() { // under lock_
		IUnknown *t = tokens_[first_];
		first_ = (first_ + 1) % ARRAYSIZE(tokens_);
		count_--;
		return t;
	}

	void halt() { // under run_
		SetEvent(stop_);
		for (HANDLE *t : {&reader_, &sender_})
			if (*t) { WaitForSingleObject(*t, INFINITE); CloseHandle(*t); *t = nullptr; }
		delete[] shown_; delete[] next_;
		shown_ = next_ = nullptr;
	}

	void black() {
		Lock l(frameLock_);
		memset(shown_, 16, W * H);
		memset(shown_ + W * H, 128, W * H / 2);
	}

	// frames from the helper, for as long as it is there
	void read() {
		HANDLE done = CreateEventW(nullptr, TRUE, FALSE, nullptr);
		if (!done) return;
		do {
			// identification only: whoever made the pipe cannot act as the camera service
			HANDLE pipe = CreateFileW(PIPE, GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
			if (pipe == INVALID_HANDLE_VALUE) continue;
			while (readFrame(pipe, done)) {
				{ Lock l(frameLock_); BYTE *t = shown_; shown_ = next_; next_ = t; }
				SetEvent(fresh_);
			}
			CloseHandle(pipe);
			black();
		} while (WaitForSingleObject(stop_, 500) == WAIT_TIMEOUT);
		CloseHandle(done);
	}

	bool readFrame(HANDLE pipe, HANDLE done) {
		for (DWORD at = 0; at < SIZE_NV12;) {
			OVERLAPPED o = {};
			o.hEvent = done;
			DWORD n = 0;
			if (!ReadFile(pipe, next_ + at, SIZE_NV12 - at, nullptr, &o)) {
				if (GetLastError() != ERROR_IO_PENDING) return false;
				HANDLE w[] = {stop_, done};
				if (WaitForMultipleObjects(2, w, FALSE, INFINITE) == WAIT_OBJECT_0) CancelIoEx(pipe, &o);
			}
			if (!GetOverlappedResult(pipe, &o, &n, TRUE) || !n) return false; // TRUE: the buffer stays ours until the read is really over
			at += n;
		}
		return true;
	}

	// one sample for every request: the next new frame, or the last one again after 40 ms
	void deliver() {
		HANDLE ask[] = {stop_, asked_}, frame[] = {stop_, fresh_};
		for (;;) {
			bool waiting;
			{ Lock l(lock_); waiting = count_ > 0; }
			if (!waiting) {
				if (WaitForMultipleObjects(2, ask, FALSE, INFINITE) == WAIT_OBJECT_0) return;
				continue;
			}
			if (WaitForMultipleObjects(2, frame, FALSE, 40) == WAIT_OBJECT_0) return;
			Ptr<IUnknown> token;
			Ptr<IMFMediaEventQueue> q;
			{
				Lock l(lock_);
				if (!count_ || !queue_.p) continue;
				token.p = pop();
				q.p = queue_.p;
				q.p->AddRef();
			}
			Ptr<IMFSample> s;
			HRESULT hr = sample(s.out());
			if (SUCCEEDED(hr) && token.p) hr = s->SetUnknown(MFSampleExtension_Token, token);
			if (SUCCEEDED(hr)) q->QueueEventParamUnk(MEMediaSample, GUID_NULL, S_OK, s);
			else q->QueueEventParamVar(MEError, GUID_NULL, hr, nullptr);
		}
	}

	HRESULT sample(IMFSample **out) {
		Ptr<IMFMediaBuffer> b;
		TRY(MFCreateMemoryBuffer(SIZE_NV12, b.out()));
		BYTE *p;
		TRY(b->Lock(&p, nullptr, nullptr));
		{ Lock l(frameLock_); memcpy(p, shown_, SIZE_NV12); }
		b->Unlock();
		TRY(b->SetCurrentLength(SIZE_NV12));
		Ptr<IMFSample> s;
		TRY(MFCreateSample(s.out()));
		TRY(s->AddBuffer(b));
		TRY(s->SetSampleTime(MFGetSystemTime()));
		TRY(s->SetSampleDuration(333333));
		return give<IMFSample>(s, out);
	}
};

class Source final : public IMFMediaSourceEx, public IMFGetService, public IKsControl {
	SRWLOCK lock_ = SRWLOCK_INIT;
	Ptr<IMFMediaEventQueue> queue_;
	Ptr<IMFPresentationDescriptor> pd_;
	Ptr<IMFAttributes> attrs_;
	Stream *stream_ = nullptr;
	bool seen_ = false; // the stream was already announced

public:
	REFCOUNT
	NO_KS_CONTROLS
	EVENTS(queue_, lock_)

	Source() { InterlockedIncrement(&g_objects); }
	~Source() {
		Shutdown();
		if (stream_) stream_->Release();
		InterlockedDecrement(&g_objects);
	}

	HRESULT init(IMFAttributes *from) {
		TRY(MFCreateEventQueue(queue_.out()));
		TRY(MFCreateAttributes(attrs_.out(), 1));
		TRY(from->CopyAllItems(attrs_));
		stream_ = new (std::nothrow) Stream(this);
		if (!stream_) return E_OUTOFMEMORY;
		TRY(stream_->init());
		IMFStreamDescriptor *d[] = {stream_->descriptor()};
		TRY(MFCreatePresentationDescriptor(1, d, pd_.out()));
		return pd_->SelectStream(0);
	}

	STDMETHODIMP QueryInterface(REFIID id, void **out) override {
		if (!out) return E_POINTER;
		*out = nullptr;
		if (id == IID_IUnknown || id == IID_IMFMediaEventGenerator || id == IID_IMFMediaSource || id == IID_IMFMediaSourceEx) *out = static_cast<IMFMediaSourceEx *>(this);
		else if (id == IID_IMFGetService) *out = static_cast<IMFGetService *>(this);
		else if (id == IID_KsControl) *out = static_cast<IKsControl *>(this);
		else return E_NOINTERFACE;
		AddRef();
		return S_OK;
	}

	// IMFMediaSource
	STDMETHODIMP GetCharacteristics(DWORD *c) override {
		if (!c) return E_POINTER;
		TRY(alive());
		*c = MFMEDIASOURCE_IS_LIVE;
		return S_OK;
	}
	STDMETHODIMP CreatePresentationDescriptor(IMFPresentationDescriptor **out) override {
		if (!out) return E_POINTER;
		TRY(alive());
		return pd_->Clone(out);
	}
	STDMETHODIMP Start(IMFPresentationDescriptor *pd, const GUID *format, const PROPVARIANT *pos) override {
		if (!pd || !pos) return E_INVALIDARG;
		if (format && *format != GUID_NULL) return MF_E_UNSUPPORTED_TIME_FORMAT;
		TRY(alive());
		BOOL selected = FALSE;
		Ptr<IMFStreamDescriptor> d;
		TRY(pd->GetStreamDescriptorByIndex(0, &selected, d.out()));
		if (selected) {
			Ptr<IMFMediaEventQueue> q;
			bool wasSeen;
			{
				Lock l(lock_);
				if (!queue_.p) return MF_E_SHUTDOWN;
				q.p = queue_.p;
				q->AddRef();
				wasSeen = seen_;
				seen_ = true;
			}
			TRY(q->QueueEventParamUnk(wasSeen ? MEUpdatedStream : MENewStream, GUID_NULL, S_OK, static_cast<IMediaStream2 *>(stream_)));
			TRY(stream_->start());
		} else stream_->stop();
		PROPVARIANT now;
		PropVariantInit(&now);
		now.vt = VT_I8;
		now.hVal.QuadPart = MFGetSystemTime();
		return QueueEvent(MESourceStarted, GUID_NULL, S_OK, &now);
	}
	STDMETHODIMP Stop() override {
		TRY(alive());
		stream_->stop();
		stream_->QueueEvent(MEStreamStopped, GUID_NULL, S_OK, nullptr);
		return QueueEvent(MESourceStopped, GUID_NULL, S_OK, nullptr);
	}
	STDMETHODIMP Pause() override { return MF_E_INVALID_STATE_TRANSITION; } // live
	STDMETHODIMP Shutdown() override {
		if (stream_) stream_->shutdown();
		Lock l(lock_);
		if (!queue_.p) return MF_E_SHUTDOWN;
		queue_->Shutdown();
		queue_.reset();
		return S_OK;
	}

	// IMFMediaSourceEx
	STDMETHODIMP GetSourceAttributes(IMFAttributes **out) override { TRY(alive()); return give<IMFAttributes>(attrs_, out); }
	STDMETHODIMP GetStreamAttributes(DWORD id, IMFAttributes **out) override {
		TRY(alive());
		return id == 0 ? give<IMFAttributes>(stream_->attributes(), out) : MF_E_INVALIDSTREAMNUMBER;
	}
	STDMETHODIMP SetD3DManager(IUnknown *) override { return S_OK; } // frames stay in system memory

	STDMETHODIMP GetService(REFGUID, REFIID, LPVOID *out) override {
		if (out) *out = nullptr;
		return MF_E_UNSUPPORTED_SERVICE;
	}

private:
	HRESULT alive() { Lock l(lock_); return queue_.p ? S_OK : MF_E_SHUTDOWN; }
};

STDMETHODIMP Stream::GetMediaSource(IMFMediaSource **out) {
	if (!out) return E_POINTER;
	*out = nullptr;
	Lock l(lock_);
	if (!source_ || !source_->tryAddRef()) return MF_E_SHUTDOWN;
	*out = static_cast<IMFMediaSource *>(source_);
	return S_OK;
}

// What the camera service creates first; it is also a bag of attributes.
class Activate final : public IMFActivate {
	SRWLOCK lock_ = SRWLOCK_INIT;
	Ptr<IMFAttributes> a_;
	Ptr<Source> source_;

public:
	REFCOUNT
	Activate() { InterlockedIncrement(&g_objects); }
	~Activate() { InterlockedDecrement(&g_objects); }
	HRESULT init() { return MFCreateAttributes(a_.out(), 1); }

	STDMETHODIMP QueryInterface(REFIID id, void **out) override {
		if (!out) return E_POINTER;
		*out = nullptr;
		if (id != IID_IUnknown && id != IID_IMFAttributes && id != IID_IMFActivate) return E_NOINTERFACE;
		*out = static_cast<IMFActivate *>(this);
		AddRef();
		return S_OK;
	}

	STDMETHODIMP ActivateObject(REFIID id, void **out) override {
		if (!out) return E_POINTER;
		*out = nullptr;
		Ptr<Source> local;
		{
			Lock l(lock_);
			if (!source_.p) {
				Ptr<Source> s;
				s.p = new (std::nothrow) Source();
				if (!s.p) return E_OUTOFMEMORY;
				TRY(s->init(a_));
				source_.p = s.p;
				s.p = nullptr;
			}
			local.p = source_.p;
			local->AddRef();
		}
		return local->QueryInterface(id, out);
	}
	STDMETHODIMP ShutdownObject() override {
		Ptr<Source> local;
		{
			Lock l(lock_);
			local.p = source_.p;
			source_.p = nullptr;
		}
		if (local.p) local->Shutdown();
		return S_OK;
	}
	STDMETHODIMP DetachObject() override {
		Ptr<Source> local;
		{
			Lock l(lock_);
			local.p = source_.p;
			source_.p = nullptr;
		}
		return S_OK;
	}

	STDMETHODIMP GetItem(REFGUID k, PROPVARIANT *v) override { return a_->GetItem(k, v); }
	STDMETHODIMP GetItemType(REFGUID k, MF_ATTRIBUTE_TYPE *t) override { return a_->GetItemType(k, t); }
	STDMETHODIMP CompareItem(REFGUID k, REFPROPVARIANT v, WINBOOL *r) override { return a_->CompareItem(k, v, r); }
	STDMETHODIMP Compare(IMFAttributes *o, MF_ATTRIBUTES_MATCH_TYPE t, WINBOOL *r) override { return a_->Compare(o, t, r); }
	STDMETHODIMP GetUINT32(REFGUID k, UINT32 *v) override { return a_->GetUINT32(k, v); }
	STDMETHODIMP GetUINT64(REFGUID k, UINT64 *v) override { return a_->GetUINT64(k, v); }
	STDMETHODIMP GetDouble(REFGUID k, double *v) override { return a_->GetDouble(k, v); }
	STDMETHODIMP GetGUID(REFGUID k, GUID *v) override { return a_->GetGUID(k, v); }
	STDMETHODIMP GetStringLength(REFGUID k, UINT32 *n) override { return a_->GetStringLength(k, n); }
	STDMETHODIMP GetString(REFGUID k, LPWSTR s, UINT32 n, UINT32 *l) override { return a_->GetString(k, s, n, l); }
	STDMETHODIMP GetAllocatedString(REFGUID k, LPWSTR *s, UINT32 *l) override { return a_->GetAllocatedString(k, s, l); }
	STDMETHODIMP GetBlobSize(REFGUID k, UINT32 *n) override { return a_->GetBlobSize(k, n); }
	STDMETHODIMP GetBlob(REFGUID k, UINT8 *b, UINT32 n, UINT32 *l) override { return a_->GetBlob(k, b, n, l); }
	STDMETHODIMP GetAllocatedBlob(REFGUID k, UINT8 **b, UINT32 *l) override { return a_->GetAllocatedBlob(k, b, l); }
	STDMETHODIMP GetUnknown(REFGUID k, REFIID id, LPVOID *o) override { return a_->GetUnknown(k, id, o); }
	STDMETHODIMP SetItem(REFGUID k, REFPROPVARIANT v) override { return a_->SetItem(k, v); }
	STDMETHODIMP DeleteItem(REFGUID k) override { return a_->DeleteItem(k); }
	STDMETHODIMP DeleteAllItems() override { return a_->DeleteAllItems(); }
	STDMETHODIMP SetUINT32(REFGUID k, UINT32 v) override { return a_->SetUINT32(k, v); }
	STDMETHODIMP SetUINT64(REFGUID k, UINT64 v) override { return a_->SetUINT64(k, v); }
	STDMETHODIMP SetDouble(REFGUID k, double v) override { return a_->SetDouble(k, v); }
	STDMETHODIMP SetGUID(REFGUID k, REFGUID v) override { return a_->SetGUID(k, v); }
	STDMETHODIMP SetString(REFGUID k, LPCWSTR s) override { return a_->SetString(k, s); }
	STDMETHODIMP SetBlob(REFGUID k, const UINT8 *b, UINT32 n) override { return a_->SetBlob(k, b, n); }
	STDMETHODIMP SetUnknown(REFGUID k, IUnknown *u) override { return a_->SetUnknown(k, u); }
	STDMETHODIMP LockStore() override { return a_->LockStore(); }
	STDMETHODIMP UnlockStore() override { return a_->UnlockStore(); }
	STDMETHODIMP GetCount(UINT32 *n) override { return a_->GetCount(n); }
	STDMETHODIMP GetItemByIndex(UINT32 i, GUID *k, PROPVARIANT *v) override { return a_->GetItemByIndex(i, k, v); }
	STDMETHODIMP CopyAllItems(IMFAttributes *to) override { return a_->CopyAllItems(to); }
};

class Factory final : public IClassFactory {
public:
	STDMETHODIMP QueryInterface(REFIID id, void **out) override {
		if (!out) return E_POINTER;
		*out = nullptr;
		if (id != IID_IUnknown && id != IID_IClassFactory) return E_NOINTERFACE;
		*out = this;
		return S_OK;
	}
	STDMETHODIMP_(ULONG) AddRef() override { return 2; } // static
	STDMETHODIMP_(ULONG) Release() override { return 1; }
	STDMETHODIMP CreateInstance(IUnknown *outer, REFIID id, void **out) override {
		if (!out) return E_POINTER;
		*out = nullptr;
		if (outer) return CLASS_E_NOAGGREGATION;
		Ptr<Activate> a;
		a.p = new (std::nothrow) Activate();
		if (!a.p) return E_OUTOFMEMORY;
		TRY(a->init());
		return a->QueryInterface(id, out);
	}
	STDMETHODIMP LockServer(BOOL lock) override {
		lock ? InterlockedIncrement(&g_objects) : InterlockedDecrement(&g_objects);
		return S_OK;
	}
};

static Factory g_factory;

extern "C" __declspec(dllexport) HRESULT WINAPI DllGetClassObject(REFCLSID clsid, REFIID id, void **out) {
	if (clsid == CLSID_PhoneCamera) return g_factory.QueryInterface(id, out);
	if (out) *out = nullptr;
	return CLASS_E_CLASSNOTAVAILABLE;
}

extern "C" __declspec(dllexport) HRESULT WINAPI DllCanUnloadNow() { return g_objects ? S_FALSE : S_OK; }
