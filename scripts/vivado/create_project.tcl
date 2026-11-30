source [file join [file dirname [file normalize [info script]]] "common.tcl"]

puts "========================================"
puts " HELPDESK BELL - CREATE VIVADO PROJECT"
puts " Repo: $repo_root"
puts " Part: $fpga_part"
puts " Top:  $top_entity"
puts "========================================"

set rtl_files [find_files_recursive $rtl_dir [list "*.vhd" "*.vhdl"]]
set xdc_files [find_files_recursive $constraints_dir [list "*.xdc"]]
set sim_files [find_files_recursive $sim_dir [list "*.vhd" "*.vhdl"]]

require_files $rtl_files "synthesizable VHDL files" $rtl_dir
require_files $xdc_files "XDC constraint files" $constraints_dir

file mkdir $build_root
if {[file exists $project_dir]} {
    file delete -force $project_dir
}

create_project $project_name $project_dir -part $fpga_part -force
set_property target_language VHDL [current_project]
set_property simulator_language Mixed [current_project]
set_property BOARD_PART {} [current_project]

add_files -fileset sources_1 $rtl_files
set_property FILE_TYPE {VHDL 2008} [get_files $rtl_files]

add_files -fileset constrs_1 $xdc_files

if {[llength $sim_files] > 0} {
    add_files -fileset sim_1 $sim_files
    set_property FILE_TYPE {VHDL 2008} [get_files $sim_files]
    update_compile_order -fileset sim_1
}

set_property TOP $top_entity [get_filesets sources_1]
update_compile_order -fileset sources_1

puts "Compile order:"
foreach f [get_files -compile_order sources -used_in synthesis] {
    puts "  [file tail $f]"
}
puts "Created: $project_file"
close_project
puts "=== PROJECT CREATION COMPLETE ==="
