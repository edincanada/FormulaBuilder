/*
 * Copyright 2026 Ed Arvelaez
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#import <UIKit/UIKit.h>
#include <cstdio>
#define main formula_consumer_main
#include "../cpp/main.cpp"
#undef main

@interface ConsumerDelegate : UIResponder <UIApplicationDelegate>
@property(strong, nonatomic) UIWindow *window;
@end
@implementation ConsumerDelegate
- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)options {
    (void)application; (void)options;
    NSString *documents = NSSearchPathForDirectoriesInDomains(NSDocumentDirectory, NSUserDomainMask, YES).firstObject;
    NSString *resultPath = [documents stringByAppendingPathComponent:@"result.txt"];
    [@"started" writeToFile:resultPath atomically:YES encoding:NSUTF8StringEncoding error:nil];
    NSString *logPath = [documents stringByAppendingPathComponent:@"consumer.log"];
    freopen(logPath.UTF8String, "w", stdout);
    freopen(logPath.UTF8String, "a", stderr);
    setvbuf(stdout, nullptr, _IONBF, 0);
    setvbuf(stderr, nullptr, _IONBF, 0);
    NSString *library = [[[NSBundle mainBundle] privateFrameworksPath]
        stringByAppendingPathComponent:@"FormulaBuilder.framework/FormulaBuilder"];
    NSString *fixture = [[NSBundle mainBundle] pathForResource:@"identity" ofType:@"json"];
    char *args[] = {const_cast<char *>("consumer"), const_cast<char *>(library.UTF8String), const_cast<char *>(fixture.UTF8String)};
    int result = formula_consumer_main(3, args);
    NSString *status = result == 0 ? @"passed" : @"failed";
    [status writeToFile:resultPath atomically:YES encoding:NSUTF8StringEncoding error:nil];
    self.window = [[UIWindow alloc] initWithFrame:[UIScreen mainScreen].bounds];
    self.window.rootViewController = [UIViewController new];
    [self.window makeKeyAndVisible];
    return YES;
}
@end
int main(int argc, char **argv) {
    @autoreleasepool { return UIApplicationMain(argc, argv, nil, NSStringFromClass([ConsumerDelegate class])); }
}
