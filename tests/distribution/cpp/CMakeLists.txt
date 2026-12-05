# Copyright 2026 Ed Arvelaez
#
# Licensed under the Apache License, Version 2.0 (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
#     http://www.apache.org/licenses/LICENSE-2.0
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.

cmake_minimum_required(VERSION 3.20)
project(FormulaBuilderConsumer LANGUAGES CXX)
find_package(FormulaBuilder CONFIG REQUIRED PATHS "${CMAKE_CURRENT_SOURCE_DIR}/../../../bindings/cpp" NO_DEFAULT_PATH)
add_executable(consumer main.cpp)
target_link_libraries(consumer PRIVATE FormulaBuilder::Cpp)

add_executable(embedded_consumer embedded.cpp)
target_link_libraries(embedded_consumer PRIVATE FormulaBuilder::Cpp)
if(MSVC)
  target_compile_options(embedded_consumer PRIVATE /we4715)
else()
  target_compile_options(embedded_consumer PRIVATE -Werror=return-type)
endif()
