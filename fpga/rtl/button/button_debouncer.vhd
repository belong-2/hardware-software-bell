library IEEE;
use IEEE.STD_LOGIC_1164.ALL;
use IEEE.NUMERIC_STD.ALL;

entity button_debouncer is
    generic (
        CLOCK_HZ    : positive := 100_000_000;
        DEBOUNCE_MS : positive := 20
    );
    port (
        clk             : in  std_logic;
        button_async    : in  std_logic;
        button_debounced : out std_logic
    );
begin
    assert CLOCK_HZ >= 1_000
        report "CLOCK_HZ must be at least 1 kHz"
        severity failure;

    assert DEBOUNCE_MS <= 1_000
        report "DEBOUNCE_MS must not exceed 1000 ms"
        severity failure;
end entity;

architecture RTL of button_debouncer is
    constant STABLE_CYCLES : positive := (CLOCK_HZ / 1_000) * DEBOUNCE_MS;

    signal sync_ff1       : std_logic := '0';
    signal sync_ff2       : std_logic := '0';
    signal stable_state   : std_logic := '0';
    signal stable_counter : natural range 0 to STABLE_CYCLES - 1 := 0;
begin
    -- Two flip-flops synchronize the mechanical button input to CLK100MHZ.
    synchronize : process(clk)
    begin
        if rising_edge(clk) then
            sync_ff1 <= button_async;
            sync_ff2 <= sync_ff1;
        end if;
    end process;

    -- Change the output only after the new input level remains unchanged
    -- for the complete debounce interval. This debounces press and release.
    debounce : process(clk)
    begin
        if rising_edge(clk) then
            if sync_ff2 = stable_state then
                stable_counter <= 0;
            elsif stable_counter = STABLE_CYCLES - 1 then
                stable_state   <= sync_ff2;
                stable_counter <= 0;
            else
                stable_counter <= stable_counter + 1;
            end if;
        end if;
    end process;

    button_debounced <= stable_state;
end architecture;
