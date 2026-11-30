## Basys 3 100 MHz oscillator
set_property PACKAGE_PIN W5 [get_ports CLK100MHZ]
set_property IOSTANDARD LVCMOS33 [get_ports CLK100MHZ]
create_clock -add -name sys_clk_pin -period 10.000 -waveform {0 5} [get_ports CLK100MHZ]


## Basys 3 center pushbutton (BTNC), active high
set_property PACKAGE_PIN U18 [get_ports BUTTON_CENTER]
set_property IOSTANDARD LVCMOS33 [get_ports BUTTON_CENTER]


## Pmod JC10 -> Pico GP0
## FPGA sends debounced button state to Pico
set_property PACKAGE_PIN R18 [get_ports PICO_BUTTON_OUT]
set_property IOSTANDARD LVCMOS33 [get_ports PICO_BUTTON_OUT]
set_property DRIVE 8 [get_ports PICO_BUTTON_OUT]
set_property SLEW SLOW [get_ports PICO_BUTTON_OUT]


## Pmod JC? <- Pico GP5
## Pico sends Helpdesk Bell workflow indicator state to FPGA
set_property PACKAGE_PIN P17 [get_ports PICO_LED_STATE_IN]
set_property IOSTANDARD LVCMOS33 [get_ports PICO_LED_STATE_IN]


## Basys 3 onboard LED 0
set_property PACKAGE_PIN U16 [get_ports LED0]
set_property IOSTANDARD LVCMOS33 [get_ports LED0]
