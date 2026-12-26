// Lower filter below HidBth for the first-generation Magic Trackpad.
// It only changes completed Bluetooth reads that hold a touch report; everything else passes through.
#include <ntddk.h>
#include <wdf.h>
#include <bthdef.h>
#include <bthioctl.h>
#include <bthddi.h>
#include "Pad.h"

#define STATS_PERIOD_MS 5000

typedef struct _DEVICE_CONTEXT {
    volatile LONG Reads;         // completed Bluetooth reads
    volatile LONG Padded;        // touch reports delivered at full length
    volatile LONG NoRoom;        // touch reports HidBth gave too small a buffer for
    volatile LONG LastCapacity;  // buffer size of the most recent touch report
    volatile LONG LastLength;    // its length before padding
    volatile LONG LastRemaining; // its RemainingBufferSize before padding
    LONG SavedReads;
} DEVICE_CONTEXT;
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(DEVICE_CONTEXT, GetDeviceContext)

// Captured before sending, because the Bluetooth stack may change the BRB.
typedef struct _READ_CONTEXT {
    struct _BRB_L2CA_ACL_TRANSFER* Transfer;
    PUCHAR Buffer;
    PMDL Mdl;
    ULONG Capacity;
} READ_CONTEXT;
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(READ_CONTEXT, GetReadContext)

DRIVER_INITIALIZE DriverEntry;
static EVT_WDF_DRIVER_DEVICE_ADD EvtDeviceAdd;
static EVT_WDF_IO_QUEUE_IO_INTERNAL_DEVICE_CONTROL EvtInternalDeviceControl;
static EVT_WDF_REQUEST_COMPLETION_ROUTINE EvtReadComplete;
static EVT_WDF_TIMER EvtSaveStats;

NTSTATUS DriverEntry(_In_ PDRIVER_OBJECT DriverObject, _In_ PUNICODE_STRING RegistryPath)
{
    WDF_DRIVER_CONFIG config;
    WDF_DRIVER_CONFIG_INIT(&config, EvtDeviceAdd);
    return WdfDriverCreate(DriverObject, RegistryPath, WDF_NO_OBJECT_ATTRIBUTES, &config, WDF_NO_HANDLE);
}

static NTSTATUS EvtDeviceAdd(_In_ WDFDRIVER Driver, _Inout_ PWDFDEVICE_INIT DeviceInit)
{
    WDF_OBJECT_ATTRIBUTES attributes;
    WDF_IO_QUEUE_CONFIG queue;
    WDF_TIMER_CONFIG timerConfig;
    WDFDEVICE device;
    WDFTIMER timer;
    NTSTATUS status;

    UNREFERENCED_PARAMETER(Driver);
    WdfFdoInitSetFilter(DeviceInit);
    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, READ_CONTEXT);
    WdfDeviceInitSetRequestAttributes(DeviceInit, &attributes);

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attributes, DEVICE_CONTEXT);
    status = WdfDeviceCreate(&DeviceInit, &attributes, &device);
    if (!NT_SUCCESS(status)) return status;

    // Parallel and not power managed: requests must flow exactly as they would without the filter.
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queue, WdfIoQueueDispatchParallel);
    queue.PowerManaged = WdfFalse;
    queue.EvtIoInternalDeviceControl = EvtInternalDeviceControl;
    status = WdfIoQueueCreate(device, &queue, WDF_NO_OBJECT_ATTRIBUTES, WDF_NO_HANDLE);
    if (!NT_SUCCESS(status)) return status;

    // Statistics are optional, so a failure here must not stop the trackpad from working.
    WDF_TIMER_CONFIG_INIT_PERIODIC(&timerConfig, EvtSaveStats, STATS_PERIOD_MS);
    timerConfig.AutomaticSerialization = FALSE;
    timerConfig.TolerableDelay = 1000;
    WDF_OBJECT_ATTRIBUTES_INIT(&attributes);
    attributes.ParentObject = device;
    attributes.ExecutionLevel = WdfExecutionLevelPassive;
    if (NT_SUCCESS(WdfTimerCreate(&timerConfig, &attributes, &timer)))
        WdfTimerStart(timer, WDF_REL_TIMEOUT_IN_MS(STATS_PERIOD_MS));
    return STATUS_SUCCESS;
}

static BOOLEAN IsRead(_In_ WDFREQUEST Request, _In_ ULONG IoControlCode, _Out_ READ_CONTEXT* Read)
{
    WDF_REQUEST_PARAMETERS parameters;
    BRB_HEADER* brb;
    struct _BRB_L2CA_ACL_TRANSFER* transfer;

    RtlZeroMemory(Read, sizeof(*Read));
    if (IoControlCode != IOCTL_INTERNAL_BTH_SUBMIT_BRB) return FALSE;
    WDF_REQUEST_PARAMETERS_INIT(&parameters);
    WdfRequestGetParameters(Request, &parameters);
    brb = (BRB_HEADER*)parameters.Parameters.Others.Arg1;
    if (brb == NULL || brb->Type != BRB_L2CA_ACL_TRANSFER) return FALSE;
    transfer = (struct _BRB_L2CA_ACL_TRANSFER*)brb;
    if (!(transfer->TransferFlags & ACL_TRANSFER_DIRECTION_IN)) return FALSE;

    Read->Transfer = transfer;
    Read->Buffer = (PUCHAR)transfer->Buffer;
    Read->Mdl = transfer->BufferMDL;
    Read->Capacity = transfer->BufferSize;
    if (Read->Buffer == NULL) {
        if (Read->Mdl == NULL) return FALSE;
        Read->Capacity = min(Read->Capacity, MmGetMdlByteCount(Read->Mdl));
    }
    return TRUE;
}

static VOID EvtInternalDeviceControl(_In_ WDFQUEUE Queue, _In_ WDFREQUEST Request, _In_ size_t OutputBufferLength,
    _In_ size_t InputBufferLength, _In_ ULONG IoControlCode)
{
    WDFDEVICE device = WdfIoQueueGetDevice(Queue);
    WDF_REQUEST_SEND_OPTIONS options;
    PWDF_REQUEST_SEND_OPTIONS sendOptions = WDF_NO_SEND_OPTIONS;

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    if (IsRead(Request, IoControlCode, GetReadContext(Request))) {
        WdfRequestFormatRequestUsingCurrentType(Request);
        WdfRequestSetCompletionRoutine(Request, EvtReadComplete, GetDeviceContext(device));
    } else {
        WDF_REQUEST_SEND_OPTIONS_INIT(&options, WDF_REQUEST_SEND_OPTION_SEND_AND_FORGET);
        sendOptions = &options;
    }
    if (!WdfRequestSend(Request, WdfDeviceGetIoTarget(device), sendOptions))
        WdfRequestComplete(Request, WdfRequestGetStatus(Request));
}

// May run at DISPATCH_LEVEL.
static VOID EvtReadComplete(_In_ WDFREQUEST Request, _In_ WDFIOTARGET Target,
    _In_ PWDF_REQUEST_COMPLETION_PARAMS Params, _In_ WDFCONTEXT Context)
{
    DEVICE_CONTEXT* stats = (DEVICE_CONTEXT*)Context;
    READ_CONTEXT* read = GetReadContext(Request);

    UNREFERENCED_PARAMETER(Target);
    if (NT_SUCCESS(Params->IoStatus.Status)) {
        PUCHAR data = read->Buffer;
        if (data == NULL)
            data = (PUCHAR)MmGetSystemAddressForMdlSafe(read->Mdl, NormalPagePriority | MdlMappingNoExecute);
        InterlockedIncrement(&stats->Reads);
        if (data != NULL) {
            ULONG received = read->Transfer->BufferSize;
            ULONG length = received;
            PAD_RESULT result = PadPacket(data, &length, read->Capacity);
            if (result != PadNotTouch) {
                InterlockedExchange(&stats->LastCapacity, (LONG)read->Capacity);
                InterlockedExchange(&stats->LastLength, (LONG)received);
                InterlockedExchange(&stats->LastRemaining, (LONG)read->Transfer->RemainingBufferSize);
                InterlockedIncrement(result == PadDone ? &stats->Padded : &stats->NoRoom);
            }
            if (result == PadDone) {
                // RemainingBufferSize is the unused part of the buffer, so it shrinks as the report grows.
                read->Transfer->BufferSize = length;
                if (read->Transfer->RemainingBufferSize != 0) read->Transfer->RemainingBufferSize = read->Capacity - length;
            }
        }
    }
    WdfRequestCompleteWithInformation(Request, Params->IoStatus.Status, Params->IoStatus.Information);
}

static VOID SaveValue(_In_ WDFKEY Key, _In_ PCWSTR Name, _In_ LONG Value)
{
    UNICODE_STRING name;
    RtlInitUnicodeString(&name, Name);
    (VOID)WdfRegistryAssignULong(Key, &name, (ULONG)Value);
}

// PASSIVE_LEVEL. Only counts and sizes are saved, never touch data.
static VOID EvtSaveStats(_In_ WDFTIMER Timer)
{
    DEVICE_CONTEXT* stats = GetDeviceContext((WDFDEVICE)WdfTimerGetParentObject(Timer));
    LONG reads = stats->Reads;
    WDFKEY key;

    if (reads == stats->SavedReads) return;
    if (!NT_SUCCESS(WdfDriverOpenParametersRegistryKey(WdfGetDriver(), KEY_SET_VALUE, WDF_NO_OBJECT_ATTRIBUTES, &key))) return;
    SaveValue(key, L"Reads", reads);
    SaveValue(key, L"Padded", stats->Padded);
    SaveValue(key, L"NoRoom", stats->NoRoom);
    SaveValue(key, L"LastCapacity", stats->LastCapacity);
    SaveValue(key, L"LastLength", stats->LastLength);
    SaveValue(key, L"LastRemaining", stats->LastRemaining);
    WdfRegistryClose(key);
    stats->SavedReads = reads;
}
