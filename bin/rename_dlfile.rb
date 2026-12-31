#!/usr/bin/env ruby
# frozen_string_literal: true

require 'fileutils'

# Windowsで使えない文字を、見た目の近い文字に置き換える (tray/FileNames.cs と同じ対応)
SPECIAL_LETTERS_MAP = {
  '/' => "\u2044",
  ':' => '：',
  '?' => '？',
  '*' => '＊',
  '"' => '＂',
  '<' => '＜',
  '>' => '＞',
  '|' => '｜',
  '\\' => '＼'
}.freeze
def substitute_special_letters(original)
  original.gsub(%r{[/:?*"<>|\\]}, SPECIAL_LETTERS_MAP).gsub(/[[:cntrl:]]/, ' ').strip
end

BASEDIR = '/app/downloads'

$stdin.each do |line|
  cid, basename = line.chomp.split("\t")
  org = File.join(BASEDIR, "#{cid}.zip")
  FileUtils.mv(org, File.join(BASEDIR, "#{substitute_special_letters(basename)}.zip")) if File.file?(org)
end
