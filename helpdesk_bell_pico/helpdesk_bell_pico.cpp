#include <array>
#include <cstdint>

#include "bsp/board.h"
#include "pico/stdlib.h"
#include "tusb.h"

namespace
{
    //------------------------------------------------------------------
    // Protocol
    //------------------------------------------------------------------

    constexpr uint8_t PROTOCOL_VERSION = 2;

    enum class EventType : uint8_t
    {
        Sync = 1,
        Pressed = 2,
        Released = 3
    };

    enum class CommandType : uint8_t
    {
        Sync = 1,
        SetIndicatorState = 2
    };

    enum class IndicatorState : uint8_t
    {
        Idle = 0,
        Waiting = 1,
        Assigned = 2
    };

    struct ButtonEvent
    {
        uint8_t version;
        uint8_t event_type;
        uint8_t button_id;
        uint8_t state;
        uint32_t sequence;
    };

    static_assert(
        sizeof(ButtonEvent) == 8,
        "ButtonEvent must remain 8 bytes");

    struct HostCommand
    {
        uint8_t version;
        uint8_t command_type;
        uint8_t button_id;
        uint8_t value;
        uint32_t reserved;
    };

    static_assert(
        sizeof(HostCommand) == 8,
        "HostCommand must remain 8 bytes");

    //------------------------------------------------------------------
    // Hardware
    //------------------------------------------------------------------

    struct ButtonChannel
    {
        uint8_t id;

        uint button_gpio;
        uint indicator_gpio;

        bool previous_button_state;

        IndicatorState indicator_state;

        bool flash_state;
        absolute_time_t next_flash_at;
    };

    constexpr uint32_t FLASH_INTERVAL_MS = 500;

    std::array<ButtonChannel, 5> channels{{{1,
                                            0,
                                            5,
                                            false,
                                            IndicatorState::Idle,
                                            false,
                                            {}},
                                           {2,
                                            1,
                                            6,
                                            false,
                                            IndicatorState::Idle,
                                            false,
                                            {}},
                                           {3,
                                            2,
                                            7,
                                            false,
                                            IndicatorState::Idle,
                                            false,
                                            {}},
                                           {4,
                                            3,
                                            8,
                                            false,
                                            IndicatorState::Idle,
                                            false,
                                            {}},
                                           {5,
                                            4,
                                            9,
                                            false,
                                            IndicatorState::Idle,
                                            false,
                                            {}}}};

    uint32_t sequence_number = 0;

    bool host_synchronized = false;

    //------------------------------------------------------------------
    // Channel lookup
    //------------------------------------------------------------------

    ButtonChannel *find_channel(
        uint8_t button_id)
    {
        for (auto &channel : channels)
        {
            if (channel.id == button_id)
            {
                return &channel;
            }
        }

        return nullptr;
    }

    //------------------------------------------------------------------
    // USB events
    //------------------------------------------------------------------

    bool send_event(
        EventType event_type,
        uint8_t button_id,
        bool state)
    {
        if (!tud_vendor_mounted())
        {
            return false;
        }

        if (
            tud_vendor_write_available() <
            sizeof(ButtonEvent))
        {
            return false;
        }

        const ButtonEvent event{
            PROTOCOL_VERSION,
            static_cast<uint8_t>(event_type),
            button_id,
            static_cast<uint8_t>(
                state ? 1 : 0),
            ++sequence_number};

        const uint32_t written =
            tud_vendor_write(
                &event,
                sizeof(event));

        if (written != sizeof(event))
        {
            return false;
        }

        tud_vendor_write_flush();

        return true;
    }

    //------------------------------------------------------------------
    // Indicators
    //------------------------------------------------------------------

    void update_board_led()
    {
        bool any_button_pressed = false;

        for (const auto &channel : channels)
        {
            if (gpio_get(channel.button_gpio))
            {
                any_button_pressed = true;
                break;
            }
        }

        board_led_write(any_button_pressed);
    }

    void set_indicator_output(
        ButtonChannel &channel,
        bool state)
    {
        gpio_put(
            channel.indicator_gpio,
            state);
    }

    void set_indicator_state(
        ButtonChannel &channel,
        IndicatorState state)
    {
        channel.indicator_state = state;

        switch (state)
        {
        case IndicatorState::Idle:
        {
            channel.flash_state = false;

            set_indicator_output(
                channel,
                false);

            break;
        }

        case IndicatorState::Waiting:
        {
            /*
             * Start the waiting indication visibly ON.
             *
             * It will then alternate every 500 ms.
             */
            channel.flash_state = true;

            set_indicator_output(
                channel,
                true);

            channel.next_flash_at =
                make_timeout_time_ms(
                    FLASH_INTERVAL_MS);

            break;
        }

        case IndicatorState::Assigned:
        {
            channel.flash_state = true;

            set_indicator_output(
                channel,
                true);

            break;
        }
        }
    }

    void process_indicators()
    {
        const absolute_time_t now =
            get_absolute_time();

        for (auto &channel : channels)
        {
            if (
                channel.indicator_state !=
                IndicatorState::Waiting)
            {
                continue;
            }

            if (
                absolute_time_diff_us(
                    now,
                    channel.next_flash_at) > 0)
            {
                continue;
            }

            channel.flash_state =
                !channel.flash_state;

            set_indicator_output(
                channel,
                channel.flash_state);

            channel.next_flash_at =
                make_timeout_time_ms(
                    FLASH_INTERVAL_MS);
        }
    }

    //------------------------------------------------------------------
    // Physical button initialization
    //------------------------------------------------------------------

    void initialize_button_states()
    {
        constexpr uint32_t
            RELEASE_STABLE_MS = 50;

        while (true)
        {
            tud_task();

            bool all_released = true;

            for (const auto &channel : channels)
            {
                if (
                    gpio_get(
                        channel.button_gpio))
                {
                    all_released = false;
                    break;
                }
            }

            if (all_released)
            {
                sleep_ms(
                    RELEASE_STABLE_MS);

                all_released = true;

                for (
                    const auto &channel :
                    channels)
                {
                    if (
                        gpio_get(
                            channel.button_gpio))
                    {
                        all_released = false;
                        break;
                    }
                }

                if (all_released)
                {
                    break;
                }
            }

            sleep_ms(1);
        }

        for (auto &channel : channels)
        {
            channel.previous_button_state =
                gpio_get(
                    channel.button_gpio);
        }
    }

    //------------------------------------------------------------------
    // Synchronization
    //------------------------------------------------------------------

    void synchronize_with_host()
    {
        host_synchronized = false;

        // Re-establish the physical state of every button.
        for (auto &channel : channels)
        {
            set_indicator_state(
                channel,
                IndicatorState::Idle);

            channel.previous_button_state =
                gpio_get(channel.button_gpio);
        }

        update_board_led();

        // Send Windows the baseline state for all five inputs.
        for (const auto &channel : channels)
        {
            while (
                !send_event(
                    EventType::Sync,
                    channel.id,
                    channel.previous_button_state))
            {
                tud_task();
            }
        }

        host_synchronized = true;
    }

    //------------------------------------------------------------------
    // Host commands
    //------------------------------------------------------------------

    void process_host_commands()
    {
        while (
            tud_vendor_available() >=
            sizeof(HostCommand))
        {
            HostCommand command{};

            const uint32_t received =
                tud_vendor_read(
                    &command,
                    sizeof(command));

            if (
                received !=
                sizeof(command))
            {
                continue;
            }

            if (
                command.version !=
                PROTOCOL_VERSION)
            {
                continue;
            }

            switch (
                static_cast<CommandType>(
                    command.command_type))
            {
            case CommandType::Sync:
            {
                synchronize_with_host();
                break;
            }

            case CommandType::
                SetIndicatorState:
            {
                if (!host_synchronized)
                {
                    break;
                }

                ButtonChannel *channel =
                    find_channel(
                        command.button_id);

                if (channel == nullptr)
                {
                    break;
                }

                const auto state =
                    static_cast<
                        IndicatorState>(
                        command.value);

                switch (state)
                {
                case IndicatorState::Idle:
                case IndicatorState::Waiting:
                case IndicatorState::Assigned:
                    set_indicator_state(
                        *channel,
                        state);
                    break;

                default:
                    /*
                     * Invalid state values are deliberately
                     * ignored.
                     */
                    break;
                }

                break;
            }

            default:
                /*
                 * Unknown commands are deliberately ignored.
                 */
                break;
            }
        }
    }

    //------------------------------------------------------------------
    // Buttons
    //------------------------------------------------------------------

    void process_buttons()
    {
        for (auto &channel : channels)
        {
            const bool current_state =
                gpio_get(channel.button_gpio);

            if (
                current_state ==
                channel.previous_button_state)
            {
                continue;
            }

            channel.previous_button_state =
                current_state;

            /*
             * Always track physical state, even while the channel is
             * Waiting or Assigned.
             *
             * That prevents an old edge from suddenly appearing when
             * the channel returns to Idle.
             */
            if (
                !host_synchronized ||
                channel.indicator_state !=
                    IndicatorState::Idle)
            {
                continue;
            }

            if (current_state)
            {
                /*
                 * A successful press immediately moves this channel
                 * into Waiting.
                 *
                 * That locally locks out additional presses while
                 * Windows/PSU/Teams catches up.
                 */
                if (
                    send_event(
                        EventType::Pressed,
                        channel.id,
                        true))
                {
                    set_indicator_state(
                        channel,
                        IndicatorState::Waiting);
                }
            }
            else
            {
                send_event(
                    EventType::Released,
                    channel.id,
                    false);
            }
        }

        update_board_led();
    }
}

//--------------------------------------------------------------------
// Main
//--------------------------------------------------------------------

int main()
{
    board_init();

    //------------------------------------------------------------------
    // Inputs: GP0-GP4
    //------------------------------------------------------------------

    for (const auto &channel : channels)
    {
        gpio_init(
            channel.button_gpio);

        gpio_set_dir(
            channel.button_gpio,
            GPIO_IN);

        gpio_pull_down(
            channel.button_gpio);
    }

    //------------------------------------------------------------------
    // Outputs: GP5-GP9
    //------------------------------------------------------------------

    for (const auto &channel : channels)
    {
        gpio_init(
            channel.indicator_gpio);

        gpio_set_dir(
            channel.indicator_gpio,
            GPIO_OUT);

        gpio_put(
            channel.indicator_gpio,
            false);
    }

    /*
     * Pico onboard LED is no longer part of the production button UI.
     * Leave it off.
     */
    board_led_write(false);

    tusb_init();

    initialize_button_states();

    //------------------------------------------------------------------
    // Main service loop
    //------------------------------------------------------------------

    while (true)
    {
        tud_task();

        process_host_commands();

        process_buttons();

        process_indicators();

        tight_loop_contents();
    }
}