// Direct2D may issue one AddTriangles call per triangle. Keep the synchronous
// SDK sink on the stack and cross into the managed sink only for full batches
// and the final tail. No sorting, coordinate conversion or device sharing.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <d2d1.h>
#include <algorithm>

class BatchSink final : public ID2D1TessellationSink {
    static constexpr UINT32 capacity = 256;
    ID2D1TessellationSink* target;
    D2D1_TRIANGLE buffer[capacity];
    UINT32 count = 0;

    void flush() {
        if (count) target->AddTriangles(buffer, count);
        count = 0;
    }

public:
    explicit BatchSink(ID2D1TessellationSink* sink) : target(sink) {}

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** object) override {
        if (!object) return E_POINTER;
        *object = nullptr;
        if (id != __uuidof(IUnknown) && id != __uuidof(ID2D1TessellationSink)) return E_NOINTERFACE;
        *object = static_cast<ID2D1TessellationSink*>(this);
        AddRef();
        return S_OK;
    }

    // Tessellate borrows the sink for this call only.
    ULONG STDMETHODCALLTYPE AddRef() override { return 2; }
    ULONG STDMETHODCALLTYPE Release() override { return 1; }

    void STDMETHODCALLTYPE AddTriangles(const D2D1_TRIANGLE* triangles, UINT32 n) override {
        while (n > 0) {
            const UINT32 take = std::min(n, capacity - count);
            if (take == 1) buffer[count] = *triangles;
            else memcpy(buffer + count, triangles, sizeof(*triangles) * take);
            count += take;
            n -= take;
            triangles += take;
            if (count == capacity) flush();
        }
    }

    HRESULT STDMETHODCALLTYPE Close() override {
        flush();
        return S_OK;
    }
};

extern "C" __declspec(dllexport) HRESULT v2d_tessellate_v1(
    ID2D1Geometry* geometry, float tolerance, ID2D1TessellationSink* target)
{
    if (!geometry || !target) return E_POINTER;
    BatchSink sink(target);
    const auto identity = D2D1::Matrix3x2F::Identity();
    const auto result = geometry->Tessellate(&identity, tolerance, &sink);
    if (FAILED(result)) return result;
    return sink.Close();
}
