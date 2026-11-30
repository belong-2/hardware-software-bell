#include <cstdint>
#include <cstring>

#include "pico/unique_id.h"
#include "tusb.h"

namespace
{
    constexpr uint16_t USB_VID = 0xCAFE; // Development only.
    constexpr uint16_t USB_PID = 0x4012; // New PID to avoid cached failed bindings.
    constexpr uint16_t USB_BCD = 0x0100;

    constexpr uint8_t ITF_NUM_VENDOR = 0;
    constexpr uint8_t ITF_NUM_TOTAL = 1;
    constexpr uint8_t EPNUM_VENDOR_OUT = 0x01;
    constexpr uint8_t EPNUM_VENDOR_IN = 0x81;
    constexpr uint8_t VENDOR_REQUEST_MICROSOFT = 2;

    constexpr uint16_t CONFIG_TOTAL_LEN = TUD_CONFIG_DESC_LEN + TUD_VENDOR_DESC_LEN;

// TinyUSB simple-device MS OS 2.0 layout:
// 10-byte set header + 20-byte compatible-ID + 132-byte registry property = 162 bytes.
#define MS_OS_20_DESC_LEN 0xA2
#define BOS_TOTAL_LEN (TUD_BOS_DESC_LEN + TUD_BOS_MICROSOFT_OS_DESC_LEN)

    const tusb_desc_device_t device_descriptor = {
        .bLength = sizeof(tusb_desc_device_t),
        .bDescriptorType = TUSB_DESC_DEVICE,
        .bcdUSB = 0x0201,
        .bDeviceClass = 0,
        .bDeviceSubClass = 0,
        .bDeviceProtocol = 0,
        .bMaxPacketSize0 = CFG_TUD_ENDPOINT0_SIZE,
        .idVendor = USB_VID,
        .idProduct = USB_PID,
        .bcdDevice = USB_BCD,
        .iManufacturer = 0x01,
        .iProduct = 0x02,
        .iSerialNumber = 0x03,
        .bNumConfigurations = 0x01,
    };

    const uint8_t configuration_descriptor[] = {
        TUD_CONFIG_DESCRIPTOR(1, ITF_NUM_TOTAL, 0, CONFIG_TOTAL_LEN,
                              TUSB_DESC_CONFIG_ATT_REMOTE_WAKEUP, 100),
        TUD_VENDOR_DESCRIPTOR(ITF_NUM_VENDOR, 0x04,
                              EPNUM_VENDOR_OUT, EPNUM_VENDOR_IN, 64),
    };

    // For a simple, single-function device, TinyUSB's known-good example puts
    // WINUSB and DeviceInterfaceGUIDs directly under the descriptor-set header.
    const uint8_t desc_ms_os_20[] = {
        // Set header
        U16_TO_U8S_LE(0x000A),
        U16_TO_U8S_LE(MS_OS_20_SET_HEADER_DESCRIPTOR),
        U32_TO_U8S_LE(0x06030000),
        U16_TO_U8S_LE(MS_OS_20_DESC_LEN),

        // Compatible-ID descriptor: request the in-box WinUSB driver
        U16_TO_U8S_LE(0x0014),
        U16_TO_U8S_LE(MS_OS_20_FEATURE_COMPATBLE_ID),
        'W',
        'I',
        'N',
        'U',
        'S',
        'B',
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,

        // Registry property descriptor
        U16_TO_U8S_LE(MS_OS_20_DESC_LEN - 0x0A - 0x14),
        U16_TO_U8S_LE(MS_OS_20_FEATURE_REG_PROPERTY),
        U16_TO_U8S_LE(0x0007), // REG_MULTI_SZ
        U16_TO_U8S_LE(0x002A), // "DeviceInterfaceGUIDs\0" UTF-16LE byte length

        'D',
        0x00,
        'e',
        0x00,
        'v',
        0x00,
        'i',
        0x00,
        'c',
        0x00,
        'e',
        0x00,
        'I',
        0x00,
        'n',
        0x00,
        't',
        0x00,
        'e',
        0x00,
        'r',
        0x00,
        'f',
        0x00,
        'a',
        0x00,
        'c',
        0x00,
        'e',
        0x00,
        'G',
        0x00,
        'U',
        0x00,
        'I',
        0x00,
        'D',
        0x00,
        's',
        0x00,
        0x00,
        0x00,

        U16_TO_U8S_LE(0x0050), // Property data length

        // {6B89673F-283D-4B1E-AF38-8D6464B64800} UTF-16LE
        '{',
        0x00,
        '6',
        0x00,
        'B',
        0x00,
        '8',
        0x00,
        '9',
        0x00,
        '6',
        0x00,
        '7',
        0x00,
        '3',
        0x00,
        'F',
        0x00,
        '-',
        0x00,
        '2',
        0x00,
        '8',
        0x00,
        '3',
        0x00,
        'D',
        0x00,
        '-',
        0x00,
        '4',
        0x00,
        'B',
        0x00,
        '1',
        0x00,
        'E',
        0x00,
        '-',
        0x00,
        'A',
        0x00,
        'F',
        0x00,
        '3',
        0x00,
        '8',
        0x00,
        '-',
        0x00,
        '8',
        0x00,
        'D',
        0x00,
        '6',
        0x00,
        '4',
        0x00,
        '6',
        0x00,
        '4',
        0x00,
        'B',
        0x00,
        '6',
        0x00,
        '4',
        0x00,
        '8',
        0x00,
        '0',
        0x00,
        '0',
        0x00,
        '}',
        0x00,
        0x00,
        0x00,
        0x00,
        0x00,
    };

    static_assert(sizeof(desc_ms_os_20) == MS_OS_20_DESC_LEN,
                  "MS OS 2.0 descriptor must be exactly 162 bytes");

    const uint8_t desc_bos[] = {
        TUD_BOS_DESCRIPTOR(BOS_TOTAL_LEN, 1),
        TUD_BOS_MS_OS_20_DESCRIPTOR(MS_OS_20_DESC_LEN, VENDOR_REQUEST_MICROSOFT),
    };

    const char *string_descriptors[] = {
        nullptr,
        "Brad Long Labs",
        "Helpdesk Bell Button",
        nullptr,
        "WinUSB Button Interface",
    };

    uint16_t string_buffer[33];
    char serial_ascii[2 * PICO_UNIQUE_BOARD_ID_SIZE_BYTES + 1];
} // namespace

extern "C" uint8_t const *tud_descriptor_device_cb(void)
{
    return reinterpret_cast<uint8_t const *>(&device_descriptor);
}

extern "C" uint8_t const *tud_descriptor_configuration_cb(uint8_t)
{
    return configuration_descriptor;
}

extern "C" uint8_t const *tud_descriptor_bos_cb(void)
{
    return desc_bos;
}

extern "C" uint16_t const *tud_descriptor_string_cb(uint8_t index, uint16_t)
{
    uint8_t count = 0;

    if (index == 0)
    {
        string_buffer[1] = 0x0409;
        count = 1;
    }
    else
    {
        const char *value = nullptr;
        if (index == 3)
        {
            pico_get_unique_board_id_string(serial_ascii, sizeof(serial_ascii));
            value = serial_ascii;
        }
        else if (index < (sizeof(string_descriptors) / sizeof(string_descriptors[0])))
        {
            value = string_descriptors[index];
        }

        if (!value)
            return nullptr;
        count = static_cast<uint8_t>(std::strlen(value));
        if (count > 31)
            count = 31;
        for (uint8_t i = 0; i < count; ++i)
            string_buffer[1 + i] = static_cast<uint16_t>(value[i]);
    }

    string_buffer[0] = static_cast<uint16_t>((TUSB_DESC_STRING << 8) | (2 * count + 2));
    return string_buffer;
}

extern "C" bool tud_vendor_control_xfer_cb(uint8_t rhport,
                                           uint8_t stage,
                                           tusb_control_request_t const *request)
{
    if (stage != CONTROL_STAGE_SETUP)
        return true;

    if (request->bmRequestType_bit.type == TUSB_REQ_TYPE_VENDOR &&
        request->bRequest == VENDOR_REQUEST_MICROSOFT &&
        request->wIndex == 0x0007)
    {
        return tud_control_xfer(rhport,
                                request,
                                const_cast<uint8_t *>(desc_ms_os_20),
                                sizeof(desc_ms_os_20));
    }

    return false;
}
