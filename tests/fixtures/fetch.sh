#!/usr/bin/env bash
# Downloads the other authors' mods the compatibility tests run against into
# tests/fixtures/Mods. They are not ours to keep in this repository.
#
# tests/fixtures/prmicompat gets the mod Packrat's MoreInventorys support replaced, for
# checking the two side by side. It is kept apart because Packrat stands down for it.
set -euo pipefail

root="$(cd "$(dirname "$0")" && pwd)"
site=https://mods.vintagestory.at/download

fetch() { # folder file path sha256
    local to="$root/$1/$2"
    mkdir -p "$root/$1"
    [ -f "$to" ] && { echo "have  $2"; return; }
    echo "fetch $2"
    curl -fsSL -o "$to.part" "$site/$3"
    echo "$4  $to.part" | sha256sum -c --quiet
    mv "$to.part" "$to"
}

fetch Mods advancedchestsforked_1.0.3.zip 120062/advancedchestsforked_v1.0.3_vs1.22.zip 36579fae5639063b0bdc63cd00203343a7fd9db6e97e747fc92c739de77fa869
fetch Mods bettercrates_1.10.0.zip        89572/BetterCrates_v1.10.0.zip                6ee8c198152611c13b8c162ece775bd137aa3cc6cc161acf264168cf4fa36335
fetch Mods chiseleverywhere_0.7.1.zip     125075/chiseleverywhere_0.7.1.zip             142bfb97ece825283a33effa357ea7b8b2491a1a56b603aabb5b8ca7a471e320
fetch Mods containersbundle_1.4.1.zip     133182/containersbundle_1.4.1.zip             964b3113cfa56754a26e0217d42fc51a465a1b0cc3481719ba4fe80d19525124
fetch Mods eternalschests_0.9.9.zip       152877/EternalS-Chests-0.9.9.zip              99a10ccd3591d70226ec08d5093d84c479a26fbeaa696ee8fc361e492c98827e
fetch Mods moreinventorys_2.0.0.zip       115422/MoreInventorys_1.22.6-2.0.0.zip        6b327732a4025f065a7f9ec014239ea0f8ae6d27c1855f76ed814ea742dacfb1
fetch Mods primitivesurvival_5.1.4.zip    123599/primitivesurvival_5.1.4.zip            9a107b107dada0f12e423533222c6541874fb646d0e263f75c211e37a28fa379
fetch Mods sortablestorage_3.0.0.zip      81763/sortablestorage_3.0.0.zip               934cfd4e386d427cc1ccf179352586786572958bfb20bfb72c87eee8f715a190
fetch Mods storagecontroller_1.2.2.zip    86274/storagecontroller+1.2.2.zip             5ee84b19751625274695aec336cf5eff4439c49768b6dc66180aaa4bebfd30bf
fetch prmicompat prmicompat_2.8.0.zip     129982/prmicompat_2.8.0.zip                   19a3aaec2d212eb608468c461eb5349ba045eb6714285bd0d1f0b4dad4d88bd2
